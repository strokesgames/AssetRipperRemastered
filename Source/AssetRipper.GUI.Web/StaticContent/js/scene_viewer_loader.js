// Loads the meshes and textures of a scene, the important ones first.
//
// First comes the first part of the geometry, which has what is large in the first picture. Then the other parts and small
// versions of all textures, three requests at a time. After that the renderer says how large each texture is in the picture,
// and the ones that are too small come again.
//
// The pictures with the letters of texts have no small version, because nobody can read it. They come in the size that the picture needs.

import { parseGeometry, parseTextures } from './scene_viewer_format.js';
import { findBelow, findExtras, findGroups } from './scene_viewer_selection.js';
import { isText } from './scene_viewer_text.js';

const requestsAtOnce = 3;
const tries = 3;
/** Milliseconds before the second and the third try. */
const waits = [300, 1500];
/** Milliseconds between two looks at what the picture needs. */
const pause = 400;
const smallSize = 64;
const texturesPerAnswer = 64;
/** The small versions come in more and shorter answers, because the program can need seconds for some of them. */
const smallPerAnswer = 16;
const bytesPerAnswer = 4e6;
const megabyte = 1 << 20;
const largestGeometry = 1024 * megabyte;

/** About how many bytes a texture has when it comes with at most so many pixels on its longer side. */
export function estimateBytes({ w, h, bits, levels }, size) {
	const smaller = Math.min(1, size / Math.max(w, h));
	return Math.max(w * smaller * h * smaller * bits / 8 * (levels > 1 ? 4 / 3 : 1), 16);
}

/** The size to ask for when a texture needs so many pixels: the next power of two, and never more than the original has. */
export function sizeFor({ w, h }, pixels) {
	const full = Math.max(w, h);
	let size = smallSize;
	while (size < pixels && size < full) {
		size *= 2;
	}
	return size;
}

/**
 * Chooses the next textures to ask for, all with the same size, or null. have[i] is what is known about texture i: { size, bytes, best,
 * busy }, and spare is how many bytes the graphics card may still get.
 *
 * The first ones are those that give the most pixels on the screen for each byte. One that does not fit any more comes in a
 * smaller size.
 */
export function chooseTextures(textures, have, wanted, spare) {
	const list = [];
	textures.forEach((texture, id) => {
		const { size: now, bytes: old, best, busy } = have[id];
		if (busy || best || !(wanted[id] > now)) {
			return;
		}
		for (let size = sizeFor(texture, wanted[id]); size > now; size /= 2) {
			const bytes = estimateBytes(texture, size);
			if (bytes - old <= spare) {
				list.push({ id, size, bytes, more: bytes - old, value: Math.min(wanted[id], size) / bytes });
				break;
			}
		}
	});
	if (list.length === 0) {
		return null;
	}
	list.sort((a, b) => b.value - a.value);
	const { size } = list[0];
	const ids = [];
	let bytes = 0;
	let more = 0;
	for (const item of list) {
		if (item.size === size && ids.length < texturesPerAnswer && (ids.length === 0 || (bytes + item.bytes <= bytesPerAnswer && more + item.more <= spare))) {
			ids.push(item.id);
			bytes += item.bytes;
			more += item.more;
		}
	}
	return { ids, size };
}

/** Chooses textures that go back to the small size, because so many bytes are missing: the ones that nobody has seen for the longest time. */
export function chooseVictims(textures, have, wanted, missing) {
	const ids = [];
	const unseen = have.map((state, id) => ({ id, state })).filter(({ id, state }) => !state.busy && state.size > smallSize && wanted[id] === 0);
	for (const { id, state } of unseen.sort((a, b) => a.state.seen - b.state.seen)) {
		if (missing <= 0 || ids.length === texturesPerAnswer) {
			break;
		}
		ids.push(id);
		missing -= state.bytes - estimateBytes(textures[id], smallSize);
	}
	return ids;
}

/** Puts the small versions of textures into answers that are not too large. */
export function packSmall(textures, ids) {
	const packs = [];
	let bytes = Infinity;
	for (const id of ids) {
		const more = estimateBytes(textures[id], smallSize);
		if (bytes + more > bytesPerAnswer || packs.at(-1).length === smallPerAnswer) {
			packs.push([]);
			bytes = 0;
		}
		packs.at(-1).push(id);
		bytes += more;
	}
	return packs;
}

export class Loader {
	#state;
	#renderer;
	#abort = null;
	#active = 0;
	#stopped = true;

	#scene;
	#order = [];
	#needed = [];
	#chunks = [];
	#chunkOfMesh = new Map();
	#geometryLimit = largestGeometry;
	#small = [];
	#smallTurn = false;
	#textures = [];
	#wanted = null;
	#clock = 0;
	#timer = null;

	constructor(state, renderer) {
		this.#state = state;
		this.#renderer = renderer;
		renderer.onTexturesLost = () => {
			if (!this.#stopped) {
				this.#forgetTextures(this.#textures.map(({ failed }) => failed));
				this.#pump();
			}
		};
	}

	/**
	 * How much is there: { meshes: [done, all], textures: [done, all], letters: [done, all] }. What cannot be read is done as well. The
	 * pictures with the letters of texts only count when the picture needs them, because nobody loads the others.
	 */
	get progress() {
		const shown = this.#chunks.filter(({ info, left }) => info.shown && !left);
		const count = list => list.reduce((sum, { info }) => sum + info.meshes.length, 0);
		const isThere = ({ size, failed }) => size > 0 || failed;
		const textures = this.#textures.filter(({ needed }) => needed);
		const letters = this.#textures.filter((texture, id) => texture.hasLetters && (isThere(texture) || this.#wanted?.[id] > 0));
		return {
			meshes: [count(shown.filter(({ done }) => done)), count(shown)],
			textures: [textures.filter(isThere).length, textures.length],
			letters: [letters.filter(isThere).length, letters.length],
		};
	}

	/** Loads the scene of the state. The renderer has to know it already. */
	start() {
		const { scene } = this.#state;
		this.#abort = new AbortController();
		this.#stopped = false;
		this.#scene = scene;
		this.#chunks = scene.header.chunks.map(info => ({ info, asked: false, done: false, left: false, ready: null }));
		this.#chunkOfMesh = new Map(this.#chunks.flatMap(chunk => chunk.info.meshes.map(mesh => [mesh, chunk])));
		this.#order = this.#chunks.filter(({ info }) => info.shown);
		this.#forgetTextures([]);
		const first = this.#order[0];
		if (first === undefined) {
			this.#pump();
		} else {
			this.#loadChunk(first).then(() => this.#pump());
		}
	}

	/** Takes how many pixels each texture needs, as Renderer.draw says it. It can come after every picture, the loader looks at it when it is time. */
	update(wanted) {
		if (this.#stopped) {
			return;
		}
		this.#wanted = Float32Array.from(wanted);
		this.#clock++;
		wanted.forEach((pixels, id) => {
			if (pixels > 0) {
				this.#textures[id].seen = this.#clock;
			}
		});
		this.#timer ??= setTimeout(() => {
			this.#timer = null;
			this.#pump();
		}, pause);
	}

	/** Loads what the renderer needs to show an object while it is selected. The promise is done when it is there. */
	async needObject(object) {
		if (this.#stopped || object < 0) {
			return;
		}
		const scene = this.#scene;
		const inside = findBelow(scene, object);
		const chunks = new Set(findGroups(scene, inside, findExtras(scene, object, inside)).map(number => this.#chunkOfMesh.get(scene.groups[number].mesh)));
		const missing = [...chunks].filter(chunk => chunk !== undefined && !chunk.done);
		this.#needed.push(...missing.filter(({ asked }) => !asked));
		const ready = missing.map(chunk => {
			chunk.ready ??= Promise.withResolvers();
			return chunk.ready.promise;
		});
		this.#pump();
		await Promise.all(ready);
	}

	/** Goes on after the problem 'limit'. */
	loadRest() {
		this.#geometryLimit = Infinity;
		this.#chunks.forEach(chunk => {
			chunk.left = false;
		});
		this.#pump();
	}

	stop() {
		this.#stopped = true;
		this.#abort?.abort();
		clearTimeout(this.#timer);
		this.#timer = null;
		this.#chunks.forEach(({ ready }) => ready?.resolve());
	}

	/** Starts requests until enough are on their way. */
	#pump() {
		while (!this.#stopped && this.#active < requestsAtOnce) {
			const job = this.#nextJob();
			if (job === null) {
				return;
			}
			job().then(() => this.#pump());
		}
	}

	#nextJob() {
		const needed = this.#needed.shift();
		if (needed !== undefined) {
			return needed.asked ? () => Promise.resolve() : () => this.#loadChunk(needed);
		}
		const chunk = this.#nextChunk();
		// Small textures and geometry take turns, so that the first picture gets its colors early.
		this.#smallTurn = !this.#smallTurn;
		if (this.#small.length > 0 && (this.#smallTurn || chunk === undefined)) {
			const ids = this.#small.shift();
			return () => this.#loadTextures(ids, smallSize);
		}
		if (chunk !== undefined) {
			return () => this.#loadChunk(chunk);
		}
		return this.#nextTextures();
	}

	#nextChunk() {
		const chunk = this.#order.find(({ asked, left }) => !asked && !left);
		if (chunk === undefined) {
			return undefined;
		}
		const loaded = this.#chunks.reduce((sum, { info, asked }) => sum + (asked ? info.bytes : 0), 0);
		if (loaded === 0 || loaded + chunk.info.bytes <= this.#geometryLimit) {
			return chunk;
		}
		const rest = this.#order.filter(({ asked }) => !asked);
		rest.forEach(other => {
			other.left = true;
		});
		const text = this.#state.texts.limit.replace('{0}', this.#order.length - rest.length).replace('{1}', this.#order.length);
		this.#state.addProblem({ kind: 'limit', text });
		return undefined;
	}

	#nextTextures() {
		if (this.#wanted === null) {
			return null;
		}
		const { textures } = this.#scene.header;
		const budget = this.#state.options.textureBudget * megabyte;
		const used = this.#textures.reduce((sum, { busy, bytes, coming }) => sum + (busy ? coming : bytes), 0);
		const choice = chooseTextures(textures, this.#textures, this.#wanted, Infinity);
		if (choice === null) {
			return null;
		}
		const more = choice.ids.reduce((sum, id) => sum + estimateBytes(textures[id], choice.size) - this.#textures[id].bytes, 0);
		if (used + more <= budget) {
			return () => this.#loadTextures(choice.ids, choice.size);
		}
		const victims = chooseVictims(textures, this.#textures, this.#wanted, used + more - budget);
		if (victims.length > 0) {
			return () => this.#loadTextures(victims, smallSize);
		}
		if (this.#textures.some(({ busy }) => busy)) {
			return null;
		}
		const smaller = chooseTextures(textures, this.#textures, this.#wanted, budget - used);
		return smaller === null ? null : () => this.#loadTextures(smaller.ids, smaller.size);
	}

	async #loadChunk(chunk) {
		chunk.asked = true;
		try {
			const { meshes, problems } = await this.#get('Geometry.bin', { Chunk: this.#chunks.indexOf(chunk) }, parseGeometry);
			for (const mesh of meshes) {
				this.#renderer.addMesh(mesh);
			}
			for (const { id, reason } of problems) {
				this.#addMeshProblem(id, reason);
			}
		} catch (error) {
			if (this.#stopped) {
				return;
			}
			chunk.info.meshes.forEach(id => this.#addMeshProblem(id, error.message));
		}
		chunk.done = true;
		chunk.ready?.resolve();
	}

	async #loadTextures(ids, size) {
		const { textures } = this.#scene.header;
		ids.forEach(id => {
			this.#textures[id].busy = true;
			this.#textures[id].coming = estimateBytes(textures[id], size);
		});
		const failed = new Map(ids.map(id => [id, '']));
		const states = this.#textures;
		try {
			const answer = await this.#get('Textures.bin', { Ids: ids.join(','), Size: size, Formats: this.#renderer.formats }, parseTextures);
			for (const { id, reason } of answer.problems) {
				failed.set(id, reason);
			}
			for (const texture of answer.textures) {
				if (states === this.#textures) {
					this.#addTexture(texture, size, failed);
				}
			}
		} catch (error) {
			if (this.#stopped) {
				return;
			}
			ids.forEach(id => failed.set(id, error.message));
		}
		for (const id of ids) {
			const state = states[id];
			state.busy = false;
			state.coming = 0;
			if (failed.has(id) && states === this.#textures) {
				// What is there already stays, and nobody asks for this texture again.
				state.failed = state.best = true;
				this.#renderer.skipTexture(id);
				const { materials } = this.#scene.header;
				const object = this.#findUser(({ parts }) => parts.some(({ material }) => materials[material]?.texture === id));
				this.#state.addProblem({ kind: 'texture', text: [textures[id].name, failed.get(id)].filter(text => text !== '').join(': '), object });
				this.#addTextProblems(id);
			}
		}
	}

	#addTexture(texture, size, failed) {
		const { id, width, height, best, data } = texture;
		try {
			this.#renderer.addTexture(texture);
		} catch (error) {
			failed.set(id, error.message);
			return;
		}
		failed.delete(id);
		const state = this.#textures[id];
		// Asking for the same size again would give the same picture, even when it is a little smaller than the size.
		state.size = Math.max(width, height, size);
		state.bytes = data.length;
		state.best = best;
	}

	/** Loads, reads and tries again. Nobody asks again when the program itself says that the request is wrong. */
	async #get(name, parameters, parse) {
		const { signal } = this.#abort;
		this.#active++;
		try {
			for (let attempt = 1; ; attempt++) {
				let problem;
				let isFinal = attempt === tries;
				try {
					const response = await fetch(this.#state.url(name, parameters), { signal });
					if (response.ok) {
						return parse(await response.arrayBuffer());
					}
					problem = new Error(await response.text());
					isFinal ||= response.status < 500;
					if (response.status === 410) {
						this.#give('gone');
					}
				} catch (error) {
					problem = error;
				}
				if (this.#stopped) {
					throw problem;
				}
				if (isFinal) {
					// The browser says it with a TypeError when there was no answer at all, or only a part of one.
					if (problem instanceof TypeError) {
						this.#give('offline');
					}
					throw problem;
				}
				await new Promise(resolve => setTimeout(resolve, waits[attempt - 1]));
			}
		} finally {
			this.#active--;
		}
	}

	/** Nothing more can come. What is in the picture stays. */
	#give(kind) {
		if (!this.#stopped) {
			this.stop();
			this.#state.addProblem({ kind, text: this.#state.texts[kind] });
		}
	}

	#addMeshProblem(id, reason) {
		const isUser = ({ mesh }) => mesh === id;
		const kind = this.#scene.groups.some(group => isUser(group) && this.#findLetters(group).length > 0) ? 'text' : 'mesh';
		this.#state.addProblem({ kind, text: reason, object: this.#findUser(isUser) });
	}

	/** Every text that the game shows with this picture is missing now. */
	#addTextProblems(id) {
		const { groups, instances } = this.#scene;
		for (const group of groups.filter(other => this.#findLetters(other).includes(id))) {
			for (let i = group.first; i < group.first + group.shown; i++) {
				this.#state.addProblem({ kind: 'text', text: this.#state.texts.text_picture, object: instances[2 * i] });
			}
		}
	}

	/** The pictures with the letters of a text, or nothing for everything else. */
	#findLetters({ parts }) {
		const { materials } = this.#scene.header;
		return parts.map(({ material }) => materials[material]).filter(material => material !== undefined && isText(material)).map(({ texture }) => texture);
	}

	/** The first object of the first group that fits, or -1. */
	#findUser(fits) {
		const group = this.#scene.groups.find(fits);
		return group === undefined ? -1 : this.#scene.instances[2 * group.first];
	}

	/** Starts with the textures from nothing, except that failed ones stay away. Light maps wait until somebody wants the light of the game. */
	#forgetTextures(failed) {
		const { textures, materials } = this.#scene.header;
		const used = new Set(materials.filter(material => !isText(material)).map(({ texture }) => texture));
		const lettered = new Set(materials.filter(isText).map(({ texture }) => texture));
		this.#textures = textures.map((_, id) => {
			const isFailed = failed[id] === true;
			return { size: 0, bytes: 0, coming: 0, seen: 0, best: isFailed, busy: false, failed: isFailed, needed: used.has(id), hasLetters: lettered.has(id) && !used.has(id) };
		});
		this.#small = packSmall(textures, textures.map((_, id) => id).filter(id => used.has(id) && !this.#textures[id].failed));
	}
}
