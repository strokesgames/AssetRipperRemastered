// Draws the scene in Unity's coordinates: nothing is mirrored and no picture is turned over.
//
// A table on the graphics card has the matrices of all instances. In every frame the script goes over the instances and puts the
// numbers of the visible ones into one buffer. Then each part of a group is one draw call.

import { GraphicsCard } from './scene_viewer_card.js';
import { chooseLamps, lampsPerInstance, lampsPerRow, noLamp, numbersPerLamp, packLamps, readLights, toLight } from './scene_viewer_lights.js';
import { closestPoint, distance, inverse, largestScale, movePoint, rayThrough, viewProjection } from './scene_viewer_math.js';
import { createBoxes, hitInstance, sortHits } from './scene_viewer_pick.js';
import { findBelow, findExtras } from './scene_viewer_selection.js';
import { colorsPerInstance, instancesPerRow, lampInstancesPerRow } from './scene_viewer_shaders.js';
import { Target } from './scene_viewer_target.js';
import { isFlatScene, isText, letterDetail, readTextMaterial, setLetters } from './scene_viewer_text.js';

const background = [0.13, 0.14, 0.16];
/** What is smaller than so many pixels is not drawn. */
const smallest = 1.5;
/** More pixels than this for each unit of the page cost a lot and show nothing. */
const largestRatio = 2;
/** The picture needs no more detail than at this distance, however close the camera is. */
const closest = 0.3;
/** What is clearer than this is not hit by a click. */
const clear = 0.02;
const probesPerClick = 256;
/** So many places of the longer side of a picture are looked at to find out how bright it is. */
const measuredPlaces = 160;
/** How long the browser may take to bring a lost graphics card back, in milliseconds. */
const patience = 5000;

/** The blend modes of Unity in the order of their numbers, as WebGL calls them. */
const factors = [
	'ZERO', 'ONE', 'DST_COLOR', 'SRC_COLOR', 'ONE_MINUS_DST_COLOR', 'SRC_ALPHA', 'ONE_MINUS_SRC_COLOR', 'DST_ALPHA', 'ONE_MINUS_DST_ALPHA',
	'SRC_ALPHA_SATURATE', 'ONE_MINUS_SRC_ALPHA',
];
const Blend = Object.freeze({ zero: 0, one: 1, dstColor: 2, srcColor: 3, srcAlpha: 5, oneMinusSrcAlpha: 10 });
const lightmapKinds = { hdr: 1, rgbm: 2, dldr: 3 };
/** The pictures whose pixels are amounts of light and not colors. */
const lightPictures = new Set(['hdr', 'linear']);
/** The number of each table and picture in the programs. */
const Unit = Object.freeze({ picture: 0, lightmap: 1, instances: 2, instanceLamps: 3, lamps: 4, cellLamps: 5 });
const skyOnly = 0;
const oneColor = 3;

const withoutMaterial = { color: [0.8, 0.8, 0.8, 1], texture: -1, st: [1, 1, 0, 0], blend: [1, 0], cull: 2, cutoff: 0, queue: 2000, unlit: false, baked: false };

function readMaterial(material) {
	const [source, destination] = material.blend;
	const blended = source !== Blend.one || destination !== Blend.zero;
	const premultiply = source === Blend.one && destination === Blend.oneMinusSrcAlpha;
	// Fog has to leave the picture alone where a material only adds light or only darkens.
	const fog = destination === Blend.one ? [0, 0, 0] : source === Blend.dstColor || destination === Blend.srcColor ? [1, 1, 1] : null;
	const result = { ...material, source, destination, blended, premultiply, fog, cutout: !blended && material.cutoff > 0, hasClearParts: source === Blend.srcAlpha || premultiply };
	return isText(material) ? readTextMaterial(result) : result;
}

/**
 * What the page shows for each number in a finished picture, from 0 to 1. The picture of a linear game has light in the format of
 * the graphics card, and the page gets it with a slightly different curve.
 */
const pageColors = linear => Array.from({ length: 256 }, (_, i) => {
	const value = i / 255;
	return linear ? (value <= 0.04045 ? value / 12.92 : ((value + 0.055) / 1.055) ** 2.4) ** (1 / 2.2) : value;
});

const compareSolid = (a, b) => a.material.cutout - b.material.cutout || a.material.texture - b.material.texture || a.number - b.number || a.group.mesh - b.group.mesh;

export class Renderer {
	/** The formats that this graphics card can read, for the address of the textures. */
	formats;
	/** Something changed, so the picture has to be drawn again. */
	dirty = true;
	/** Called when the graphics card has lost everything and works again. The meshes are back then, the textures have to be loaded. */
	onTexturesLost = null;

	#canvas;
	#state;
	#gl;
	#card;
	#target;
	/** The number of pixels for one unit of the page. */
	#ratio = 1;
	#losses = 0;
	#frame = 0;

	#scene = null;
	#materials = [];
	#groups = [];
	/** Each part of a group whose mesh is there: solid ones, clear ones with what stands between them, and other sprites and texts in their order. */
	#solid = [];
	#clear = [];
	#sprites = [];
	#sorted = true;
	/** Whether the scene is a picture made of sprites, so their places decide which one covers another one, and not where the camera is. */
	#isFlat = true;
	/** Sprites and texts with this order stand between the clear things. The ones with a smaller one are behind all of these. */
	#middle = 0;
	#records = [];
	/** The groups of each mesh, by its number. */
	#users = new Map();
	#textures = [];
	/** The numbers of the textures that never come. */
	#unreadable = new Set();
	/** The middle and the radius of every instance in the world. */
	#spheres = new Float32Array(0);
	#visible = new Uint32Array(0);
	#marked = new Uint32Array(0);
	#depths = new Float32Array(0);
	#wanted = new Float32Array(0);
	#inside = new Uint8Array(0);

	#lights;
	#instanceLamps;
	#cellLamps = [];
	#withoutLamps = [];
	#instanceTable;
	#lampTable;
	#instanceLampTable;
	#cellLampTable;
	#visibleBuffer;

	/** Throws an Error with the code 'no-webgl' when the browser cannot draw. */
	constructor(canvas, state) {
		this.#canvas = canvas;
		this.#state = state;
		this.#gl = canvas.getContext('webgl2', { alpha: false, antialias: false, depth: false, powerPreference: 'high-performance' });
		if (this.#gl === null) {
			throw Object.assign(new Error('WebGL 2 is missing'), { code: 'no-webgl' });
		}
		this.#card = new GraphicsCard(this.#gl);
		this.#target = new Target(this.#gl);
		this.#visibleBuffer = this.#gl.createBuffer();
		this.formats = this.#card.formats;
		const touch = () => {
			this.dirty = true;
		};
		canvas.addEventListener('webglcontextlost', event => this.#lose(event));
		canvas.addEventListener('webglcontextrestored', () => this.#restore());
		state.addEventListener('select', () => this.#select());
		state.addEventListener('hidden', touch);
		state.addEventListener('option', touch);
		if (globalThis.ResizeObserver !== undefined) {
			new ResizeObserver(touch).observe(canvas);
		}
	}

	/** Takes the description of a scene. Its meshes and textures come later, one by one. */
	setScene(scene) {
		const gl = this.#gl;
		this.#records.forEach(({ onCard }) => this.#card.deleteMesh(onCard));
		[...this.#textures, this.#instanceTable, this.#lampTable, this.#instanceLampTable, this.#cellLampTable].forEach(texture => gl.deleteTexture(texture ?? null));

		const { header, groups, instances } = scene;
		const count = instances.length / 2;
		this.#scene = scene;
		this.#materials = header.materials.map(readMaterial);
		this.#isFlat = isFlatScene(scene);
		this.#middle = header.middle ?? 0;
		this.#groups = groups.map((group, number) => ({ ...group, number, record: null, extras: [], at: 0, drawn: 0, markedAt: 0, marked: 0, depth: 0, clear: false, letters: [] }));
		this.#users = new Map();
		for (const group of this.#groups) {
			const users = this.#users.get(group.mesh);
			if (users === undefined) {
				this.#users.set(group.mesh, [group]);
			} else {
				users.push(group);
			}
		}
		this.#solid = [];
		this.#clear = [];
		this.#sprites = [];
		this.#records = [];
		this.#textures = [];
		this.#unreadable = new Set();
		this.#spheres = new Float32Array(4 * count);
		this.#visible = new Uint32Array(2 * count);
		this.#marked = new Uint32Array(count);
		this.#depths = new Float32Array(count);
		this.#wanted = new Float32Array(header.textures.length);
		this.#lights = readLights(scene);
		this.#instanceLamps = new Uint16Array(lampsPerInstance * count).fill(noLamp);
		this.#cellLamps = [];
		this.#withoutLamps = [];
		this.#createTables();
		this.#select();
	}

	/** Takes a mesh of Geometry.bin. Its arrays are kept, because clicks are calculated with them. */
	addMesh(mesh) {
		const { box } = mesh;
		const record = {
			mesh,
			boxes: null,
			onCard: this.#card.createMesh(mesh),
			middle: [0, 1, 2].map(i => (box[i] + box[i + 3]) / 2),
			radius: Math.hypot(box[3] - box[0], box[4] - box[1], box[5] - box[2]) / 2,
			// Without a second place in the picture the first one is also the one in the light map.
			lightmapPart: measureUv(mesh.uv1 ?? mesh.uv0),
		};
		this.#records[mesh.id] = record;
		this.#users.get(mesh.id)?.forEach(group => this.#join(group, record));
		this.#sorted = false;
		this.dirty = true;
	}

	/** Takes a texture of Textures.bin, in place of the one with the same number. Throws when its data cannot be right. */
	addTexture(texture) {
		const { id } = texture;
		const created = this.#card.createTexture(texture, this.#scene.header.textures[id]);
		this.#gl.deleteTexture(this.#textures[id] ?? null);
		this.#textures[id] = created;
		this.dirty = true;
	}

	/** Says that a texture never comes, so what waits for it is drawn without a picture. */
	skipTexture(id) {
		this.#unreadable.add(id);
		this.dirty = true;
	}

	/**
	 * Draws one picture. wanted says for each texture how many pixels its longer side needs, and 0 when it is not in the picture.
	 * The next picture uses the same array.
	 */
	draw(camera) {
		return this.#draw(camera, this.#state.options, this.#state.selected);
	}

	/**
	 * How bright a picture is in one kind of light: one number from 0 to 1 for some places of it, and NaN where nothing is. This waits
	 * for the graphics card. The page shows the picture until the next one is drawn.
	 */
	measure(camera, light) {
		this.#draw(camera, { ...this.#state.options, light, fog: false }, -1);
		this.dirty = true;
		const { width, height } = this.#canvas;
		if (this.#scene === null || this.#gl.isContextLost()) {
			return new Float32Array(0);
		}
		const pixels = this.#target.read();
		const toPage = pageColors(this.#scene.header.linear);
		const step = Math.max(1, Math.floor(Math.max(width, height) / measuredPlaces));
		const result = [];
		for (let y = step >> 1; y < height; y += step) {
			for (let x = step >> 1; x < width; x += step) {
				const at = 4 * (y * width + x);
				const color = [0, 1, 2].map(i => toPage[pixels[at + i]]);
				result.push(color.every((value, i) => Math.abs(value - background[i]) < 0.01) ? NaN : Math.max(...color));
			}
		}
		return Float32Array.from(result);
	}

	#draw(camera, options, selected) {
		const gl = this.#gl;
		const result = { drawn: 0, calls: 0, triangles: 0, wanted: this.#wanted };
		this.dirty = false;
		if (this.#scene === null || gl.isContextLost()) {
			return result;
		}
		this.#resize();
		const { width, height } = this.#canvas;
		const view = viewProjection(camera, width / height);
		const near = this.#findVisible(view, camera.position, height, options, selected);
		result.drawn = this.#groups.reduce((sum, { drawn }) => sum + drawn, 0);

		const { header } = this.#scene;
		const fog = options.fog && header.environment.fog.mode > 0 ? header.environment.fog : null;
		if (options.light === 'game') {
			this.#lightInstances();
		}
		this.#frame++;
		this.#target.begin(width, height, header.linear);
		gl.viewport(0, 0, width, height);
		gl.depthMask(true);
		gl.clearColor(...toLight(fog?.color ?? background, header.linear), 1);
		gl.clear(gl.COLOR_BUFFER_BIT | gl.DEPTH_BUFFER_BIT);
		gl.enable(gl.DEPTH_TEST);
		gl.depthFunc(gl.LEQUAL);
		// A mesh without normals or colors has these.
		gl.vertexAttrib4f(1, 0, 0, 0, 0);
		gl.vertexAttrib4f(4, 1, 1, 1, 1);

		if (!this.#sorted) {
			this.#sorted = true;
			this.#solid.sort(compareSolid);
			this.#sprites.sort((a, b) => a.group.order - b.group.order);
		}
		if (!this.#isFlat) {
			this.#sprites.sort((a, b) => a.group.order - b.group.order || b.group.depth - a.group.depth || a.group.number - b.group.number);
		}
		this.#clear.sort((a, b) => a.material.queue - b.material.queue || b.group.depth - a.group.depth || a.group.number - b.group.number);
		const frame = { camera, view, matrix: viewProjection(camera, width / height, near).matrix, header, options, fog, last: {}, result };
		const front = this.#sprites.findIndex(({ group }) => group.order > this.#middle);
		const behind = front < 0 ? this.#sprites.length : front;
		const order = [...this.#solid, ...this.#sprites.slice(0, behind), ...this.#clear, ...this.#sprites.slice(behind)].filter(part => !this.#waitsForPicture(part));
		order.forEach((part, place) => {
			part.place = place;
			this.#drawPart(part, frame, part.group.at, part.group.drawn, false);
		});
		if (selected >= 0) {
			this.#drawMarks(order, frame);
		}
		this.#target.end(this.#ratio);
		return result;
	}

	/**
	 * Finds what is under a point of the canvas, in the units of the page. Gives [{ object, distance }], what the eye sees first
	 * comes first, and then what is behind it. Only what the last picture had can be hit. Without perspective a distance can be
	 * negative, because such a picture also shows what is behind the camera.
	 */
	pick(camera, x, y) {
		if (this.#scene === null) {
			return [];
		}
		const { worlds, instances, instanceColors } = this.#scene;
		const ray = rayThrough(camera, x, y, this.#canvas.clientWidth, this.#canvas.clientHeight);
		const hits = [];
		const unsure = [];
		for (const part of [...this.#solid, ...this.#clear, ...this.#sprites].filter(other => !this.#waitsForPicture(other))) {
			const { group, material } = part;
			for (let k = group.at; k < group.at + group.drawn; k++) {
				const i = this.#visible[k];
				if (!this.#meetsSphere(ray, 4 * i)) {
					continue;
				}
				const { record } = group;
				record.boxes ??= createBoxes(record.mesh);
				const texture = material.texture >= 0 ? this.#textures[material.texture] : undefined;
				const hasHoles = material.cutout || material.hasClearParts;
				for (const found of hitInstance(record.mesh, record.boxes, worlds, 12 * instances[2 * i + 1], part.submesh, ray, material.cull, hasHoles)) {
					// The sprites of one call are drawn one after the other, and each one covers the ones before it.
					const place = group.order > 0 ? part.place + (k - group.at) / group.drawn : part.place;
					const hit = { object: instances[2 * i], distance: found.distance, solid: !material.blended && group.order === 0, order: place };
					hits.push(hit);
					// A letter is hit in its whole area, because nobody can click on a thin line.
					if (hasHoles && !isText(material)) {
						const vertexAlpha = this.#usesVertexColors(group) && record.mesh.colors !== null ? weigh(record.mesh.colors, 4, 3, found) / 255 : 1;
						hit.alpha = material.color[3] * instanceColors[4 * i + 3] / 255 * vertexAlpha;
						hit.least = material.cutout ? material.cutoff : clear;
						if (texture !== undefined && record.mesh.uv0 !== null && !this.#isSingle(material.texture)) {
							unsure.push({ hit, texture, uv: placeInPicture(record.mesh.uv0, found, material.st) });
						}
					}
				}
			}
		}
		this.#lookThroughHoles(unsure);
		const objects = new Set();
		return sortHits(hits.filter(({ alpha, least }) => alpha === undefined || alpha >= least))
			.filter(({ object }) => !objects.has(object) && objects.add(object))
			.map(({ object, distance }) => ({ object, distance }));
	}

	/**
	 * A sphere around what is drawn at or below an object: { center, radius }. What the game does not show only counts when there is
	 * nothing else. Gives null when nothing is there or its mesh is not loaded yet.
	 */
	bounds(object) {
		const { instances } = this.#scene;
		const inside = findBelow(this.#scene, object);
		const shown = [];
		const others = [];
		for (const { record, first, count, shown: shownCount } of this.#groups) {
			for (let i = first; record !== null && i < first + count; i++) {
				if (inside[instances[2 * i]] === 1) {
					(i < first + shownCount ? shown : others).push(this.#spheres.subarray(4 * i, 4 * i + 4));
				}
			}
		}
		const spheres = shown.length > 0 ? shown : others;
		if (spheres.length === 0) {
			return null;
		}
		const center = [0, 1, 2].map(i => {
			let low = Infinity;
			let high = -Infinity;
			for (const sphere of spheres) {
				low = Math.min(low, sphere[i] - sphere[3]);
				high = Math.max(high, sphere[i] + sphere[3]);
			}
			return (low + high) / 2;
		});
		return { center, radius: spheres.reduce((most, sphere) => Math.max(most, distance(sphere, center) + sphere[3]), 0) };
	}

	#createTables() {
		const { instances, worlds, instanceLightmaps, instanceColors } = this.#scene;
		const count = instances.length / 2;
		const table = new Float32Array(4 * colorsPerInstance * instancesPerRow * Math.max(1, Math.ceil(count / instancesPerRow)));
		for (let i = 0; i < count; i++) {
			const at = 4 * colorsPerInstance * i;
			const matrix = instances[2 * i + 1];
			if (matrix >= 0) {
				table.set(worlds.subarray(12 * matrix, 12 * matrix + 12), at);
			} else {
				table[at] = table[at + 5] = table[at + 10] = 1;
			}
			table.set(instanceLightmaps.subarray(4 * i, 4 * i + 4), at + 12);
			for (let k = 0; k < 4; k++) {
				table[at + 16 + k] = instanceColors[4 * i + k] / 255;
			}
		}
		this.#instanceTable = this.#card.createTable(table, colorsPerInstance * instancesPerRow);
		this.#lampTable = this.#card.createTable(packLamps(this.#lights.lamps), numbersPerLamp / 4 * lampsPerRow);
		this.#createLampTables();
	}

	#createLampTables() {
		const width = lampsPerInstance / 4 * lampInstancesPerRow;
		[this.#instanceLampTable, this.#cellLampTable] = [this.#instanceLamps, this.#cellLamps].map(numbers => {
			const table = new Uint16Array(4 * width * Math.max(1, Math.ceil(numbers.length / 4 / width)));
			table.set(numbers);
			return this.#card.createTable(table, width);
		});
	}

	/** Brings a group and its mesh together: now the place of its instances is known, and it can be drawn. */
	#join(group, record) {
		const { worlds, instances } = this.#scene;
		group.record = record;
		for (let i = group.first; i < group.first + group.count; i++) {
			const at = 12 * instances[2 * i + 1];
			this.#spheres.set(movePoint(worlds, at, ...record.middle), 4 * i);
			this.#spheres[4 * i + 3] = record.radius * largestScale(worlds, at);
		}
		const { ranges } = record.mesh;
		for (const { submesh, material: number } of group.parts) {
			const count = ranges[2 * submesh + 1] ?? 0;
			if (count > 0) {
				const material = this.#materials[number] ?? readMaterial(withoutMaterial);
				const isBetween = group.order > 0 ? group.order === this.#middle : material.blended;
				const list = isBetween ? this.#clear : group.order > 0 ? this.#sprites : this.#solid;
				list.push({ group, submesh, first: ranges[2 * submesh], count, material, number, place: 0 });
				group.clear ||= material.blended;
				if (isText(material)) {
					group.letters.push(material.texture);
				}
			}
		}
		this.#withoutLamps.push(group);
	}

	#select() {
		if (this.#scene !== null) {
			const { selected } = this.#state;
			this.#inside = findBelow(this.#scene, selected);
			this.#groups.forEach(group => {
				group.extras = [];
			});
			for (const [number, instance] of findExtras(this.#scene, selected, this.#inside)) {
				this.#groups[number].extras.push(instance);
			}
		}
		this.dirty = true;
	}

	#resize() {
		const canvas = this.#canvas;
		const ratio = Math.min(globalThis.devicePixelRatio || 1, largestRatio);
		this.#ratio = ratio;
		const width = Math.max(1, Math.round(canvas.clientWidth * ratio));
		const height = Math.max(1, Math.round(canvas.clientHeight * ratio));
		if (canvas.width !== width || canvas.height !== height) {
			canvas.width = width;
			canvas.height = height;
		}
	}

	/** Fills the buffer with the instances that the camera sees, and wanted. Gives the depth where the first of them begins. */
	#findVisible(view, place, height, options, selected) {
		const { instances, header } = this.#scene;
		const { hidden } = this.#state;
		const { right, up, forward, scaleX, scaleY, flat } = view;
		const spheres = this.#spheres;
		const visible = this.#visible;
		const marked = this.#marked;
		const depths = this.#depths;
		const wanted = this.#wanted;
		const inside = this.#inside;
		const [placeX, placeY, placeZ] = place;
		const [rightX, rightY, rightZ] = right;
		const [upX, upY, upZ] = up;
		const [forwardX, forwardY, forwardZ] = forward;
		const slopeX = flat ? scaleX : Math.hypot(1, scaleX);
		const slopeY = flat ? scaleY : Math.hypot(1, scaleY);
		/** Pixels for one unit at a distance of 1, or everywhere without perspective. */
		const pixels = scaleY * height / 2;
		let used = 0;
		let usedMarks = 0;
		let near = Infinity;
		wanted.fill(0);

		for (const group of this.#groups) {
			const { record, first, shown, extras } = group;
			group.at = used;
			group.markedAt = usedMarks;
			let sum = 0;
			let perUnit = 0;
			let perLightmap = 0;
			for (let k = 0; record !== null && k < shown + extras.length; k++) {
				const i = k < shown ? first + k : extras[k - shown];
				const object = instances[2 * i];
				if (hidden[object] === 1) {
					continue;
				}
				const radius = spheres[4 * i + 3];
				const x = spheres[4 * i] - placeX;
				const y = spheres[4 * i + 1] - placeY;
				const z = spheres[4 * i + 2] - placeZ;
				const depth = x * forwardX + y * forwardY + z * forwardZ;
				const size = flat ? 1 : depth;
				if ((!flat && depth < -radius)
					|| Math.abs(x * rightX + y * rightY + z * rightZ) * scaleX - size > radius * slopeX
					|| Math.abs(x * upX + y * upY + z * upZ) * scaleY - size > radius * slopeY
					|| 2 * radius * pixels < size * smallest) {
					continue;
				}
				// A camera with perspective sees clear things, sprites and texts in the order of their distance to it.
				const away = (group.clear || group.order > 0) && !flat ? Math.hypot(x, y, z) : depth;
				depths[used] = away;
				visible[used++] = i;
				sum += away;
				near = Math.min(near, depth - radius);
				if (selected >= 0 && inside[object] === 1) {
					marked[usedMarks++] = i;
				}
				const scale = record.radius > 0 ? radius / record.radius : 1;
				let far = flat ? 1 : Math.max(depth - radius, closest);
				if (scale * pixels / far > perUnit) {
					if (!flat && far < radius) {
						far = Math.max(this.#distanceToBox(record.mesh.box, i, place), closest);
					}
					perUnit = Math.max(perUnit, scale * pixels / far);
				}
				if (group.lightmap >= 0) {
					perLightmap = Math.max(perLightmap, 2 * radius * pixels / Math.max(size, radius) / this.#lightmapPart(record, i));
				}
			}
			group.drawn = used - group.at;
			group.marked = usedMarks - group.markedAt;
			if (group.drawn === 0) {
				continue;
			}
			group.depth = sum / group.drawn;
			// Sprites are in the order of their layers already, and that one counts.
			if (group.clear && group.order === 0 && group.drawn > 1) {
				this.#sortByDepth(group.at, used);
			}
			this.#want(group, perUnit);
			const lightmap = header.lightmaps[group.lightmap] ?? -1;
			if (lightmap >= 0 && options.light === 'game') {
				wanted[lightmap] = Math.max(wanted[lightmap], perLightmap);
			}
		}
		visible.set(marked.subarray(0, usedMarks), used);
		this.#groups.forEach(group => {
			group.markedAt += used;
		});
		const gl = this.#gl;
		gl.bindBuffer(gl.ARRAY_BUFFER, this.#visibleBuffer);
		gl.bufferData(gl.ARRAY_BUFFER, visible.subarray(0, Math.max(1, used + usedMarks)), gl.STREAM_DRAW);
		return Number.isFinite(near) ? 0.99 * near : 0;
	}

	/** Remembers how large the pictures of a group have to be, when one unit of its mesh has so many pixels on the screen. */
	#want({ record, parts }, perUnit) {
		for (const { submesh, material: number } of parts) {
			const material = this.#materials[number];
			if (material !== undefined && material.texture >= 0) {
				const perPixel = record.mesh.uvDensity[submesh] * Math.sqrt(Math.abs(material.st[0] * material.st[1]));
				const detail = isText(material) ? letterDetail : 1;
				this.#wanted[material.texture] = Math.max(this.#wanted[material.texture], perPixel > 0 ? detail * perUnit / perPixel : 1);
			}
		}
	}

	/** How much of a light map belongs to one instance, from 0 to 1. */
	#lightmapPart({ lightmapPart }, i) {
		const { instanceLightmaps } = this.#scene;
		return Math.max(Math.abs(instanceLightmaps[4 * i]), Math.abs(instanceLightmaps[4 * i + 1])) * lightmapPart || 1;
	}

	#distanceToBox(box, i, point) {
		const { worlds, instances } = this.#scene;
		const at = 12 * instances[2 * i + 1];
		return distance(point, closestPoint(box, worlds, at, inverse(worlds, at), point));
	}

	/** Puts what is far away before what is close, for the instances of one draw call. */
	#sortByDepth(start, end) {
		const depths = this.#depths;
		const visible = this.#visible;
		const sorted = Array.from({ length: end - start }, (_, k) => start + k).sort((a, b) => depths[b] - depths[a]).map(k => visible[k]);
		visible.set(sorted, start);
	}

	/** Chooses the lamps of the instances whose meshes came since the last picture. */
	#lightInstances() {
		if (this.#withoutLamps.length === 0 || this.#lights.lamps.length === 0) {
			return;
		}
		const { worlds, instances, header } = this.#scene;
		for (const { record, first, count, lightmap } of this.#withoutLamps) {
			const withBaked = (header.lightmaps[lightmap] ?? -1) < 0;
			for (let i = first; i < first + count; i++) {
				this.#instanceLamps.set(chooseLamps(this.#lights, record.mesh.box, worlds, 12 * instances[2 * i + 1], withBaked, this.#cellLamps), lampsPerInstance * i);
			}
		}
		this.#withoutLamps = [];
		this.#gl.deleteTexture(this.#instanceLampTable);
		this.#gl.deleteTexture(this.#cellLampTable);
		this.#createLampTables();
	}

	/** Draws the shape of what is selected: once all of it, and once only what can be seen of it with the directions of its surface. */
	#drawMarks(order, frame) {
		const gl = this.#gl;
		const parts = order.filter(({ group }) => group.marked > 0);
		if (parts.length === 0) {
			return;
		}
		this.#target.beginMarks();
		frame.last = {};
		gl.enable(gl.POLYGON_OFFSET_FILL);
		gl.polygonOffset(-1, -1);
		for (const [compare, ...channels] of [[gl.ALWAYS, false, true, false, false], [gl.LEQUAL, true, false, true, true]]) {
			gl.depthFunc(compare);
			gl.colorMask(...channels);
			parts.forEach(part => this.#drawPart(part, frame, part.group.markedAt, part.group.marked, true));
		}
		gl.colorMask(true, true, true, true);
		gl.disable(gl.POLYGON_OFFSET_FILL);
	}

	#drawPart({ group, first, count, material }, frame, at, instances, marks) {
		if (instances === 0) {
			return;
		}
		const gl = this.#gl;
		const { last, result, options } = frame;
		const isGame = options.light === 'game';
		const defines = [...(marks ? ['CUTOUT', 'MARK'] : [...(isGame ? ['GAME_LIGHT'] : []), ...(material.cutout ? ['CUTOUT'] : [])]), ...(isText(material) ? ['LETTERS'] : [])];
		const program = this.#card.program(defines);
		const { uniforms } = program;
		if (last.program !== program) {
			gl.useProgram(program.program);
			if (program.frame !== this.#frame) {
				program.frame = this.#frame;
				this.#setFrame(uniforms, frame, isGame && !marks);
			}
			last.program = program;
			last.material = last.lightmap = last.vertexColors = last.box = undefined;
		}
		if (last.material !== material || last.marks !== marks) {
			last.material = material;
			last.marks = marks;
			this.#setMaterial(uniforms, material, frame, marks);
		}
		if (isGame && !marks && last.lightmap !== group.lightmap) {
			last.lightmap = group.lightmap;
			this.#setLightmap(uniforms, group.lightmap);
		}
		const vertexColors = this.#usesVertexColors(group);
		if (last.vertexColors !== vertexColors) {
			last.vertexColors = vertexColors;
			gl.uniform1i(uniforms.uVertexColors, vertexColors ? 1 : 0);
		}
		if (last.mirrored !== group.mirrored) {
			last.mirrored = group.mirrored;
			gl.frontFace(group.mirrored ? gl.CCW : gl.CW);
		}
		const { vertexArray, type, bytesPerIndex } = group.record.onCard;
		if (last.vertexArray !== vertexArray) {
			last.vertexArray = vertexArray;
			gl.bindVertexArray(vertexArray);
			gl.bindBuffer(gl.ARRAY_BUFFER, this.#visibleBuffer);
			last.box = undefined;
		}
		if (isGame && !marks && last.box !== group.record.mesh.box) {
			const { box } = group.record.mesh;
			last.box = box;
			gl.uniform3f(uniforms.uBoxStart, box[0], box[1], box[2]);
			gl.uniform3fv(uniforms.uBoxScale, [0, 1, 2].map(k => box[k + 3] > box[k] ? 1 / (box[k + 3] - box[k]) : 0));
		}
		gl.vertexAttribIPointer(5, 1, gl.UNSIGNED_INT, 4, 4 * at);
		gl.drawElementsInstanced(gl.TRIANGLES, count, type, first * bytesPerIndex, instances);
		result.calls++;
		result.triangles += count / 3 * instances;
	}

	/** Sets what is the same for everything in one picture. */
	#setFrame(uniforms, { camera, view, matrix, header, options, fog }, isGame) {
		const gl = this.#gl;
		gl.uniformMatrix4fv(uniforms.uView, false, matrix);
		gl.uniform3fv(uniforms.uEye, camera.position);
		gl.uniform3fv(uniforms.uForward, view.forward);
		gl.uniform1i(uniforms.uFlat, view.flat ? 1 : 0);
		gl.uniform1i(uniforms.uLinear, header.linear ? 1 : 0);
		gl.uniform1i(uniforms.uNoLight, options.light === 'colors' ? 1 : 0);
		gl.uniform1i(uniforms.uFog, fog?.mode ?? 0);
		if (fog !== null) {
			gl.uniform3f(uniforms.uFogRange, fog.density, fog.start, fog.end);
		}
		const bind = (uniform, unit, texture) => {
			gl.uniform1i(uniform, unit);
			gl.activeTexture(gl.TEXTURE0 + unit);
			gl.bindTexture(gl.TEXTURE_2D, texture);
		};
		gl.uniform1i(uniforms.uPicture, Unit.picture);
		bind(uniforms.uInstances, Unit.instances, this.#instanceTable);
		if (isGame) {
			const { ambient, sky, equator, ground, ambientIntensity } = header.environment;
			const strength = ambient === skyOnly ? ambientIntensity : 1;
			[[uniforms.uSky, sky], [uniforms.uEquator, ambient === oneColor ? sky : equator], [uniforms.uGround, ambient === oneColor ? sky : ground]].forEach(([uniform, color]) => {
				gl.uniform3fv(uniform, toLight(color, header.linear).map(value => value * strength));
			});
			gl.uniform1i(uniforms.uInverseSquare, this.#lights.inverseSquare ? 1 : 0);
			gl.uniform1i(uniforms.uLightmap, Unit.lightmap);
			bind(uniforms.uInstanceLamps, Unit.instanceLamps, this.#instanceLampTable);
			bind(uniforms.uCellLamps, Unit.cellLamps, this.#cellLampTable);
			bind(uniforms.uLamps, Unit.lamps, this.#lampTable);
		}
	}

	#setMaterial(uniforms, material, { header, fog, last }, marks) {
		const gl = this.#gl;
		const texture = material.texture >= 0 ? this.#textures[material.texture] : undefined;
		gl.activeTexture(gl.TEXTURE0 + Unit.picture);
		gl.bindTexture(gl.TEXTURE_2D, texture ?? this.#card.white);
		gl.uniform1i(uniforms.uSingle, texture !== undefined && this.#isSingle(material.texture) ? 1 : 0);
		gl.uniform1i(uniforms.uLightPicture, texture !== undefined && header.linear && lightPictures.has(header.textures[material.texture].encoding) ? 1 : 0);
		gl.uniform4fv(uniforms.uColor, material.color);
		gl.uniform4fv(uniforms.uTiling, material.st);
		gl.uniform1i(uniforms.uUnlit, material.unlit ? 1 : 0);
		gl.uniform1i(uniforms.uOnlyBaked, material.baked ? 1 : 0);
		gl.uniform1i(uniforms.uPremultiply, material.premultiply ? 1 : 0);
		gl.uniform1f(uniforms.uCutoff, material.cutout ? material.cutoff : marks && material.hasClearParts ? clear : 0);
		if (isText(material)) {
			setLetters(gl, uniforms, material.text);
		}
		if (fog !== null) {
			gl.uniform3fv(uniforms.uFogColor, material.fog ?? toLight(fog.color, header.linear));
		}
		if (last.cull !== material.cull) {
			last.cull = material.cull;
			if (material.cull === 0) {
				gl.disable(gl.CULL_FACE);
			} else {
				gl.enable(gl.CULL_FACE);
				gl.cullFace(material.cull === 1 ? gl.FRONT : gl.BACK);
			}
		}
		const [source, destination] = marks ? [Blend.one, Blend.zero] : [material.source, material.destination];
		const blend = 100 * source + destination;
		if (last.blend !== blend) {
			last.blend = blend;
			const blended = !marks && material.blended;
			if (blended) {
				gl.enable(gl.BLEND);
				gl.blendFuncSeparate(gl[factors[source] ?? 'ONE'], gl[factors[destination] ?? 'ZERO'], gl.ONE, gl.ONE_MINUS_SRC_ALPHA);
			} else {
				gl.disable(gl.BLEND);
			}
			// What can be seen through never hides what is behind it, whatever its shader says.
			gl.depthMask(!blended && !marks);
		}
	}

	/** A light map has the light of everything that stands still, so it takes the place of the ambient light and of the baked suns. */
	#setLightmap(uniforms, number) {
		const gl = this.#gl;
		const id = this.#scene.header.lightmaps[number] ?? -1;
		const texture = id >= 0 ? this.#textures[id] : undefined;
		gl.uniform1i(uniforms.uLightmapKind, texture === undefined ? 0 : lightmapKinds[this.#scene.header.textures[id].encoding] ?? lightmapKinds.dldr);
		gl.activeTexture(gl.TEXTURE0 + Unit.lightmap);
		gl.bindTexture(gl.TEXTURE_2D, texture ?? this.#card.white);
		const directions = new Float32Array(6);
		const colors = new Float32Array(6);
		this.#lights.suns.forEach(({ direction, color, baked }, i) => {
			directions.set(direction, 3 * i);
			colors.set(baked && id >= 0 ? [0, 0, 0] : color, 3 * i);
		});
		gl.uniform3fv(uniforms.uSunDirections, directions);
		gl.uniform3fv(uniforms.uSunColors, colors);
	}

	/**
	 * A sprite, and everything with holes or clear parts, has its shape from its picture. Without the picture it would be a white
	 * area in front of everything else, so it is not there before its picture is. A text is there with all of its letters or not at all.
	 */
	#waitsForPicture({ group, material: { texture, blended, cutout } }) {
		if (group.letters.length > 0) {
			return group.letters.some(id => this.#textures[id] === undefined);
		}
		return (group.order > 0 || blended || cutout) && texture >= 0 && this.#textures[texture] === undefined && !this.#unreadable.has(texture);
	}

	#usesVertexColors({ order, letters }) {
		return this.#state.options.vertexColors || order > 0 || letters.length > 0;
	}

	#isSingle(texture) {
		return this.#scene.header.textures[texture].encoding === 'single';
	}

	#meetsSphere({ origin, direction, start }, at) {
		const spheres = this.#spheres;
		const x = spheres[at] - origin[0];
		const y = spheres[at + 1] - origin[1];
		const z = spheres[at + 2] - origin[2];
		const along = x * direction[0] + y * direction[1] + z * direction[2];
		const radius = spheres[at + 3] * 1.0001;
		return x * x + y * y + z * z - along * along <= radius * radius && along + radius >= start;
	}

	/** Multiplies alpha of the hits with what their pictures have there. The first ones are enough, a click does not go deeper. */
	#lookThroughHoles(unsure) {
		const probes = unsure.sort((a, b) => a.hit.distance - b.hit.distance).slice(0, probesPerClick);
		if (probes.length > 0 && !this.#gl.isContextLost()) {
			const colors = this.#card.probe(probes);
			probes.forEach(({ hit }, i) => {
				hit.alpha *= colors[4 * i + 3] / 255;
			});
		}
	}

	#lose(event) {
		const { texts } = this.#state;
		const report = () => this.#state.addProblem({ kind: 'context_lost', text: texts.context_lost });
		this.#losses++;
		if (this.#losses > 1) {
			report();
			return;
		}
		// Without this the browser never brings it back.
		event.preventDefault();
		setTimeout(() => {
			if (this.#gl.isContextLost()) {
				report();
			}
		}, patience);
	}

	#restore() {
		this.#card = new GraphicsCard(this.#gl);
		this.#target = new Target(this.#gl);
		this.#visibleBuffer = this.#gl.createBuffer();
		this.#textures = [];
		if (this.#scene !== null) {
			this.#createTables();
			this.#records.forEach(record => {
				record.onCard = this.#card.createMesh(record.mesh);
			});
		}
		this.dirty = true;
		this.onTexturesLost?.();
	}
}

/** The longer side of the part of a light map that a mesh uses before its place in the map is applied. */
function measureUv(uv) {
	if (uv === null || uv.length === 0) {
		return 1;
	}
	let [lowX, lowY, highX, highY] = [uv[0], uv[1], uv[0], uv[1]];
	for (let i = 2; i < uv.length; i += 2) {
		lowX = Math.min(lowX, uv[i]);
		lowY = Math.min(lowY, uv[i + 1]);
		highX = Math.max(highX, uv[i]);
		highY = Math.max(highY, uv[i + 1]);
	}
	return Math.max(highX - lowX, highY - lowY) || 1;
}

/** What a triangle has at the place of a hit, from an array with size numbers for each corner. */
const weigh = (values, size, k, { corners, weights }) => corners.reduce((sum, corner, i) => sum + weights[i] * values[size * corner + k], 0);

const placeInPicture = (uv, hit, tiling) => [0, 1].map(k => weigh(uv, 2, k, hit) * tiling[k] + tiling[2 + k]);
