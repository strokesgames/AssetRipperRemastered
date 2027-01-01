// The picture before it comes to the page. A linear game adds and blends amounts of light and not colors, and the graphics card only
// does that for a picture that says that its numbers are colors. The one of the page never says it, so everything is drawn here first.

import { createProgram, showFragmentShader, showVertexShader } from './scene_viewer_shaders.js';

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

	constructor(gl) {
		this.#gl = gl;
		this.#show = { ...createProgram(gl, showVertexShader, showFragmentShader), vertexArray: gl.createVertexArray() };
	}

	/** Everything that is drawn from now on goes into this picture. */
	begin(width, height, linear) {
		if (width !== this.#width || height !== this.#height || linear !== this.#linear) {
			this.#create(width, height, linear);
		}
		this.#gl.bindFramebuffer(this.#gl.FRAMEBUFFER, this.#drawn);
	}

	/** Brings the picture to the page. */
	end() {
		const gl = this.#gl;
		const { program, uniforms, vertexArray } = this.#show;
		gl.bindFramebuffer(gl.READ_FRAMEBUFFER, this.#drawn);
		gl.bindFramebuffer(gl.DRAW_FRAMEBUFFER, this.#finished);
		gl.blitFramebuffer(0, 0, this.#width, this.#height, 0, 0, this.#width, this.#height, gl.COLOR_BUFFER_BIT, gl.NEAREST);
		gl.invalidateFramebuffer(gl.READ_FRAMEBUFFER, [gl.COLOR_ATTACHMENT0, gl.DEPTH_ATTACHMENT]);
		gl.bindFramebuffer(gl.FRAMEBUFFER, null);

		[gl.BLEND, gl.DEPTH_TEST, gl.CULL_FACE].forEach(name => gl.disable(name));
		gl.useProgram(program);
		gl.activeTexture(gl.TEXTURE0);
		gl.bindTexture(gl.TEXTURE_2D, this.#picture);
		gl.uniform1i(uniforms.uPicture, 0);
		gl.uniform1i(uniforms.uLinear, this.#linear ? 1 : 0);
		gl.bindVertexArray(vertexArray);
		gl.drawArrays(gl.TRIANGLES, 0, 3);
		gl.bindVertexArray(null);
	}

	#create(width, height, linear) {
		const gl = this.#gl;
		this.#parts.forEach(([remove, part]) => gl[remove](part));
		this.#parts = [];
		const make = (create, remove) => {
			const part = gl[create]();
			this.#parts.push([remove, part]);
			return part;
		};
		const format = linear ? gl.SRGB8_ALPHA8 : gl.RGBA8;
		const count = Math.min(samples, gl.getParameter(gl.MAX_SAMPLES));

		this.#drawn = make('createFramebuffer', 'deleteFramebuffer');
		gl.bindFramebuffer(gl.FRAMEBUFFER, this.#drawn);
		for (const [place, type] of [[gl.COLOR_ATTACHMENT0, format], [gl.DEPTH_ATTACHMENT, gl.DEPTH_COMPONENT24]]) {
			const buffer = make('createRenderbuffer', 'deleteRenderbuffer');
			gl.bindRenderbuffer(gl.RENDERBUFFER, buffer);
			gl.renderbufferStorageMultisample(gl.RENDERBUFFER, count, type, width, height);
			gl.framebufferRenderbuffer(gl.FRAMEBUFFER, place, gl.RENDERBUFFER, buffer);
		}

		this.#picture = make('createTexture', 'deleteTexture');
		gl.activeTexture(gl.TEXTURE0);
		gl.bindTexture(gl.TEXTURE_2D, this.#picture);
		gl.texStorage2D(gl.TEXTURE_2D, 1, format, width, height);
		for (const name of [gl.TEXTURE_MIN_FILTER, gl.TEXTURE_MAG_FILTER]) {
			gl.texParameteri(gl.TEXTURE_2D, name, gl.NEAREST);
		}
		this.#finished = make('createFramebuffer', 'deleteFramebuffer');
		gl.bindFramebuffer(gl.FRAMEBUFFER, this.#finished);
		gl.framebufferTexture2D(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, gl.TEXTURE_2D, this.#picture, 0);
		[this.#width, this.#height, this.#linear] = [width, height, linear];
	}
}
