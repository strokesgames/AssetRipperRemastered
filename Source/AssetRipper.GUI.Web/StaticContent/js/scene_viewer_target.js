// The picture before it comes to the page. A linear game adds and blends amounts of light and not colors, and the graphics card only
// does that for a picture that says that its numbers are colors. The one of the page never says it, so everything is drawn here first.

import { createProgram, markFragmentShader, showFragmentShader, showVertexShader } from './scene_viewer_shaders.js';

/** So many places of each pixel are looked at, which makes the edges smooth. */
const samples = 4;

export class Target {
	#gl;
	#show;
	#width = 0;
	#height = 0;
	#linear = null;
	/** What can be thrown away when the size changes: [the function that does it, the thing]. */
	#parts = [];
	#drawn = null;
	#finished = null;
	#picture = null;
	#depth = null;
	/** The shape of the selected object. It is there as soon as something is selected. */
	#marks = null;
	#hasMarks = false;
	#markProgram = null;

	constructor(gl) {
		this.#gl = gl;
		this.#show = { ...createProgram(gl, showVertexShader, showFragmentShader), vertexArray: gl.createVertexArray() };
	}

	/** Everything that is drawn from now on goes into this picture. */
	begin(width, height, linear) {
		if (width !== this.#width || height !== this.#height || linear !== this.#linear) {
			this.#create(width, height, linear);
		}
		this.#hasMarks = false;
		this.#gl.bindFramebuffer(this.#gl.FRAMEBUFFER, this.#drawn);
	}

	/** What is drawn from now on is the shape of the selected object. It is not in the picture, but the depth of the picture is there. */
	beginMarks() {
		const gl = this.#gl;
		this.#marks ??= this.#createMarks();
		this.#hasMarks = true;
		gl.bindFramebuffer(gl.FRAMEBUFFER, this.#marks.drawn);
		gl.clearColor(0, 0, 0, 0);
		gl.clear(gl.COLOR_BUFFER_BIT);
	}

	/** Brings the picture to the page, and the mark of the selected object over it. ratio is the number of pixels for one unit of the page. */
	end(ratio = 1) {
		const gl = this.#gl;
		const { program, uniforms, vertexArray } = this.#show;
		this.#finish(this.#drawn, this.#finished);
		if (this.#hasMarks) {
			this.#finish(this.#marks.drawn, this.#marks.finished);
		}
		gl.bindFramebuffer(gl.FRAMEBUFFER, null);

		[gl.BLEND, gl.DEPTH_TEST, gl.CULL_FACE].forEach(name => gl.disable(name));
		gl.useProgram(program);
		gl.activeTexture(gl.TEXTURE0);
		gl.bindTexture(gl.TEXTURE_2D, this.#picture);
		gl.uniform1i(uniforms.uPicture, 0);
		gl.uniform1i(uniforms.uLinear, this.#linear ? 1 : 0);
		gl.bindVertexArray(vertexArray);
		gl.drawArrays(gl.TRIANGLES, 0, 3);
		if (this.#hasMarks) {
			gl.useProgram(this.#marks.program);
			gl.bindTexture(gl.TEXTURE_2D, this.#marks.picture);
			gl.uniform1i(this.#marks.uniforms.uMarks, 0);
			gl.uniform1f(this.#marks.uniforms.uRatio, ratio);
			gl.enable(gl.BLEND);
			gl.blendFunc(gl.SRC_ALPHA, gl.ONE_MINUS_SRC_ALPHA);
			gl.drawArrays(gl.TRIANGLES, 0, 3);
			gl.disable(gl.BLEND);
		}
		gl.bindVertexArray(null);
	}

	/** The pixels of the last picture without the mark: four bytes for each as they are stored, the lowest row first. */
	read() {
		const gl = this.#gl;
		const pixels = new Uint8Array(4 * this.#width * this.#height);
		gl.bindFramebuffer(gl.FRAMEBUFFER, this.#finished);
		gl.readPixels(0, 0, this.#width, this.#height, gl.RGBA, gl.UNSIGNED_BYTE, pixels);
		gl.bindFramebuffer(gl.FRAMEBUFFER, null);
		return pixels;
	}

	/** Makes one color from the samples of each pixel. The samples are not needed any more then. */
	#finish(drawn, finished) {
		const gl = this.#gl;
		gl.bindFramebuffer(gl.READ_FRAMEBUFFER, drawn);
		gl.bindFramebuffer(gl.DRAW_FRAMEBUFFER, finished);
		gl.blitFramebuffer(0, 0, this.#width, this.#height, 0, 0, this.#width, this.#height, gl.COLOR_BUFFER_BIT, gl.NEAREST);
		gl.invalidateFramebuffer(gl.READ_FRAMEBUFFER, [gl.COLOR_ATTACHMENT0, gl.DEPTH_ATTACHMENT]);
	}

	#create(width, height, linear) {
		const gl = this.#gl;
		this.#parts.forEach(([remove, part]) => gl[remove](part));
		this.#parts = [];
		this.#marks = null;
		[this.#width, this.#height, this.#linear] = [width, height, linear];
		this.#depth = this.#createSamples(gl.DEPTH_COMPONENT24);
		[this.#drawn, this.#finished, this.#picture] = this.#createPicture(linear ? gl.SRGB8_ALPHA8 : gl.RGBA8);
	}

	#createMarks() {
		const [drawn, finished, picture] = this.#createPicture(this.#gl.RGBA8);
		return { ...this.#createMarkProgram(), drawn, finished, picture };
	}

	/** The program stays when the size changes. */
	#createMarkProgram() {
		this.#markProgram ??= createProgram(this.#gl, showVertexShader, markFragmentShader);
		return this.#markProgram;
	}

	/** Gives the framebuffer to draw into, the one with the finished picture, and the picture. All pictures have the same depth. */
	#createPicture(format) {
		const gl = this.#gl;
		const color = this.#createSamples(format);
		const drawn = this.#make('createFramebuffer', 'deleteFramebuffer');
		gl.bindFramebuffer(gl.FRAMEBUFFER, drawn);
		gl.framebufferRenderbuffer(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, gl.RENDERBUFFER, color);
		gl.framebufferRenderbuffer(gl.FRAMEBUFFER, gl.DEPTH_ATTACHMENT, gl.RENDERBUFFER, this.#depth);

		const picture = this.#make('createTexture', 'deleteTexture');
		gl.activeTexture(gl.TEXTURE0);
		gl.bindTexture(gl.TEXTURE_2D, picture);
		gl.texStorage2D(gl.TEXTURE_2D, 1, format, this.#width, this.#height);
		for (const name of [gl.TEXTURE_MIN_FILTER, gl.TEXTURE_MAG_FILTER]) {
			gl.texParameteri(gl.TEXTURE_2D, name, gl.NEAREST);
		}
		const finished = this.#make('createFramebuffer', 'deleteFramebuffer');
		gl.bindFramebuffer(gl.FRAMEBUFFER, finished);
		gl.framebufferTexture2D(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, gl.TEXTURE_2D, picture, 0);
		return [drawn, finished, picture];
	}

	#createSamples(format) {
		const gl = this.#gl;
		const buffer = this.#make('createRenderbuffer', 'deleteRenderbuffer');
		gl.bindRenderbuffer(gl.RENDERBUFFER, buffer);
		gl.renderbufferStorageMultisample(gl.RENDERBUFFER, Math.min(samples, gl.getParameter(gl.MAX_SAMPLES)), format, this.#width, this.#height);
		return buffer;
	}

	#make(create, remove) {
		const part = this.#gl[create]();
		this.#parts.push([remove, part]);
		return part;
	}
}
