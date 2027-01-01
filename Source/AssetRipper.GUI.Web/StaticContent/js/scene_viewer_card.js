// Everything that is made on the graphics card: programs, meshes, pictures and tables of numbers. It knows nothing about a scene.

import { createProgram, fragmentShader, probeFragmentShader, probeVertexShader, vertexShader } from './scene_viewer_shaders.js';

const anisotropy = 4;

/** The numbers of the formats in Textures.bin: the extension, the name of the format in it, and the bytes of a block of 4 x 4 pixels. */
const blockFormats = {
	1: ['s3tc', 'COMPRESSED_RGBA_S3TC_DXT1_EXT', 8],
	2: ['s3tc', 'COMPRESSED_RGBA_S3TC_DXT5_EXT', 16],
	3: ['bptc', 'COMPRESSED_RGBA_BPTC_UNORM_EXT', 16],
	4: ['bptc', 'COMPRESSED_RGB_BPTC_UNSIGNED_FLOAT_EXT', 16],
	5: ['rgtc', 'COMPRESSED_RED_RGTC1_EXT', 8],
	6: ['rgtc', 'COMPRESSED_RED_GREEN_RGTC2_EXT', 16],
};
const plainFormat = 7;

/** The size of each level of a picture, from big to small. */
export function levelSizes(code, width, height, levels) {
	const sizes = [];
	for (let i = 0; i < levels; i++) {
		const bytes = code === plainFormat ? 4 * width * height : Math.ceil(width / 4) * Math.ceil(height / 4) * blockFormats[code][2];
		sizes.push({ width, height, bytes });
		width = Math.max(1, width >> 1);
		height = Math.max(1, height >> 1);
	}
	return sizes;
}

export class GraphicsCard {
	#gl;
	#extensions;
	#programs = new Map();
	#probe = null;

	constructor(gl) {
		this.#gl = gl;
		this.#extensions = {
			s3tc: gl.getExtension('WEBGL_compressed_texture_s3tc'),
			rgtc: gl.getExtension('EXT_texture_compression_rgtc'),
			bptc: gl.getExtension('EXT_texture_compression_bptc'),
			anisotropy: gl.getExtension('EXT_texture_filter_anisotropic'),
		};
		/** The formats that this card can read, as the address of the textures wants them. */
		this.formats = ['s3tc', 'rgtc', 'bptc'].filter(name => this.#extensions[name]).join(',');
		/** The picture of everything that has none, or whose picture is not there yet. */
		this.white = gl.createTexture();
		gl.bindTexture(gl.TEXTURE_2D, this.white);
		gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA, 1, 1, 0, gl.RGBA, gl.UNSIGNED_BYTE, new Uint8Array([255, 255, 255, 255]));
		gl.pixelStorei(gl.UNPACK_ALIGNMENT, 1);
	}

	/** The variant of the program with these defines. It is built when somebody needs it for the first time. */
	program(defines) {
		const key = defines.join(' ');
		let program = this.#programs.get(key);
		if (program === undefined) {
			program = { ...createProgram(this.#gl, vertexShader, fragmentShader, defines), frame: -1 };
			this.#programs.set(key, program);
		}
		return program;
	}

	/** Copies a mesh to the card. The attribute with the number 5 is the instance, its buffer is bound when it is drawn. */
	createMesh({ positions, normals, uv0, uv1, colors, indices }) {
		const gl = this.#gl;
		const vertexArray = gl.createVertexArray();
		const buffers = [];
		const fill = (target, data) => {
			const buffer = gl.createBuffer();
			buffers.push(buffer);
			gl.bindBuffer(target, buffer);
			gl.bufferData(target, data, gl.STATIC_DRAW);
		};
		const attribute = (place, data, size, type, normalized) => {
			if (data !== null) {
				fill(gl.ARRAY_BUFFER, data);
				gl.enableVertexAttribArray(place);
				gl.vertexAttribPointer(place, size, type, normalized, 0, 0);
			}
		};
		gl.bindVertexArray(vertexArray);
		attribute(0, positions, 3, gl.FLOAT, false);
		attribute(1, normals, 4, gl.BYTE, true);
		attribute(2, uv0, 2, gl.FLOAT, false);
		attribute(3, uv1 ?? uv0, 2, gl.FLOAT, false);
		attribute(4, colors, 4, gl.UNSIGNED_BYTE, true);
		gl.enableVertexAttribArray(5);
		gl.vertexAttribDivisor(5, 1);
		fill(gl.ELEMENT_ARRAY_BUFFER, indices);
		gl.bindVertexArray(null);
		const small = indices.BYTES_PER_ELEMENT === 2;
		return { vertexArray, buffers, type: small ? gl.UNSIGNED_SHORT : gl.UNSIGNED_INT, bytesPerIndex: indices.BYTES_PER_ELEMENT };
	}

	deleteMesh({ vertexArray, buffers }) {
		this.#gl.deleteVertexArray(vertexArray);
		buffers.forEach(buffer => this.#gl.deleteBuffer(buffer));
	}

	/**
	 * Copies a texture of Textures.bin to the card. info is what the scene says about it. Throws when its size and its data do not
	 * fit together, because the card would only show something black.
	 */
	createTexture({ code, width, height, levels, data }, info) {
		const gl = this.#gl;
		const [extension, name] = blockFormats[code] ?? [];
		const isPlain = code === plainFormat;
		if (!isPlain && !this.#extensions[extension]) {
			throw new Error(`The graphics card cannot read ${info.format}.`);
		}
		const wrongStart = !(width > 0 && height > 0 && levels > 0) || (!isPlain && (width % 4 !== 0 || height % 4 !== 0));
		const sizes = wrongStart ? [] : levelSizes(code, width, height, levels);
		if (wrongStart || sizes.reduce((sum, { bytes }) => sum + bytes, 0) !== data.length) {
			throw new Error(`${data.length} bytes do not fit to ${width} x ${height} pixels and ${levels} levels of ${info.format}.`);
		}

		const texture = gl.createTexture();
		const format = isPlain ? gl.RGBA8 : this.#extensions[extension][name];
		gl.activeTexture(gl.TEXTURE0);
		gl.bindTexture(gl.TEXTURE_2D, texture);
		gl.texStorage2D(gl.TEXTURE_2D, levels, format, width, height);
		let at = 0;
		sizes.forEach((size, level) => {
			const part = data.subarray(at, at + size.bytes);
			at += size.bytes;
			if (isPlain) {
				gl.texSubImage2D(gl.TEXTURE_2D, level, 0, 0, size.width, size.height, gl.RGBA, gl.UNSIGNED_BYTE, part);
			} else {
				gl.compressedTexSubImage2D(gl.TEXTURE_2D, level, 0, 0, size.width, size.height, format, part);
			}
		});
		const wraps = [gl.REPEAT, gl.CLAMP_TO_EDGE, gl.MIRRORED_REPEAT, gl.CLAMP_TO_EDGE];
		gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_S, wraps[info.wrap[0]] ?? gl.REPEAT);
		gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_T, wraps[info.wrap[1]] ?? gl.REPEAT);
		const smaller = info.point ? [gl.NEAREST, gl.NEAREST_MIPMAP_NEAREST] : [gl.LINEAR, gl.LINEAR_MIPMAP_LINEAR];
		gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, smaller[levels > 1 ? 1 : 0]);
		gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAG_FILTER, info.point ? gl.NEAREST : gl.LINEAR);
		if (this.#extensions.anisotropy && levels > 1 && !info.point) {
			gl.texParameterf(gl.TEXTURE_2D, this.#extensions.anisotropy.TEXTURE_MAX_ANISOTROPY_EXT, anisotropy);
		}
		return texture;
	}

	/** Makes a table of numbers that a program reads with texelFetch: four numbers at each place, a float32 or a uint16 array. */
	createTable(data, width) {
		const gl = this.#gl;
		const [internal, format, type] = data instanceof Float32Array ? [gl.RGBA32F, gl.RGBA, gl.FLOAT] : [gl.RGBA16UI, gl.RGBA_INTEGER, gl.UNSIGNED_SHORT];
		const texture = gl.createTexture();
		gl.activeTexture(gl.TEXTURE0);
		gl.bindTexture(gl.TEXTURE_2D, texture);
		gl.texImage2D(gl.TEXTURE_2D, 0, internal, width, data.length / 4 / width, 0, format, type, data);
		for (const name of [gl.TEXTURE_MIN_FILTER, gl.TEXTURE_MAG_FILTER]) {
			gl.texParameteri(gl.TEXTURE_2D, name, gl.NEAREST);
		}
		return texture;
	}

	/** Reads one pixel out of each picture: [{ texture, uv }] gives four bytes for each. This waits for the card, so ask for all at once. */
	probe(points) {
		const gl = this.#gl;
		if (this.#probe === null) {
			const target = gl.createFramebuffer();
			const texture = gl.createTexture();
			this.#probe = { ...createProgram(gl, probeVertexShader, probeFragmentShader), target, texture, vertexArray: gl.createVertexArray() };
		}
		const { program, uniforms, target, texture, vertexArray } = this.#probe;
		const result = new Uint8Array(4 * points.length);
		gl.activeTexture(gl.TEXTURE0);
		gl.bindTexture(gl.TEXTURE_2D, texture);
		gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA8, points.length, 1, 0, gl.RGBA, gl.UNSIGNED_BYTE, null);
		gl.bindFramebuffer(gl.FRAMEBUFFER, target);
		gl.framebufferTexture2D(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, gl.TEXTURE_2D, texture, 0);
		gl.disable(gl.BLEND);
		gl.disable(gl.DEPTH_TEST);
		gl.useProgram(program);
		gl.uniform1i(uniforms.uPicture, 0);
		gl.bindVertexArray(vertexArray);
		points.forEach((point, i) => {
			gl.viewport(i, 0, 1, 1);
			gl.bindTexture(gl.TEXTURE_2D, point.texture);
			gl.uniform2f(uniforms.uUv, point.uv[0], point.uv[1]);
			gl.drawArrays(gl.POINTS, 0, 1);
		});
		gl.readPixels(0, 0, points.length, 1, gl.RGBA, gl.UNSIGNED_BYTE, result);
		gl.bindVertexArray(null);
		gl.bindFramebuffer(gl.FRAMEBUFFER, null);
		return result;
	}
}
