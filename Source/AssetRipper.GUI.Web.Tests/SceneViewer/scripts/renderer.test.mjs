import assert from 'node:assert/strict';
import { test } from 'node:test';
import { noLamp } from './scene_viewer_lights.js';
import { Renderer } from './scene_viewer_renderer.js';
import { fragmentShader } from './scene_viewer_shaders.js';
import { ViewerState } from './scene_viewer_state.js';

/**
 * A graphics card that only remembers. A constant is its name, a uniform keeps its value, and draws has what was set at each draw
 * call. pixel is the color that every picture has when a click asks for it.
 */
function createCard() {
	const card = { draws: [], tables: [], deleted: [], shown: [], storages: [], pixel: [255, 255, 255, 255], lost: false, extensions: true };
	let next = 1;
	let current = {};
	const state = { enabled: new Set() };
	const bound = {};
	const functions = {
		isContextLost: () => card.lost,
		getExtension: name => card.extensions ? new Proxy({}, { get: (_, constant) => constant }) : null,
		createProgram: () => ({ sources: '', values: {} }),
		createShader: () => ({ source: '' }),
		shaderSource: (shader, source) => { shader.source = source; },
		attachShader: (program, shader) => { program.sources += shader.source; },
		getShaderParameter: () => true,
		getProgramParameter: (program, name) => name === 'LINK_STATUS' ? true : uniformsOf(program).length,
		getActiveUniform: (program, i) => ({ name: uniformsOf(program)[i] }),
		getUniformLocation: (_, name) => name.replace('[0]', ''),
		useProgram: program => { current = program; },
		createTexture: () => ({ id: next++ }),
		createBuffer: () => ({ id: next++ }),
		deleteTexture: texture => { card.deleted.push(texture); },
		texImage2D: (target, level, internal, width, height, border, format, type, data) => { card.tables.push({ internal, width, height, data: data?.slice() }); },
		activeTexture: unit => { bound.unit = unit; },
		bindTexture: (_, texture) => { bound[bound.unit] = texture; },
		bufferData: (target, data, usage) => { if (usage === 'STREAM_DRAW') { card.visible = data.slice(); } },
		bindFramebuffer: (_, framebuffer) => { state.framebuffer = framebuffer; },
		renderbufferStorageMultisample: (target, samples, format, width, height) => { card.storages.push(`${format} ${width} ${height}`); },
		drawArrays: () => { card.shown.push({ ...current.values, framebuffer: state.framebuffer, enabled: [...state.enabled] }); },
		enable: name => state.enabled.add(name),
		disable: name => state.enabled.delete(name),
		blendFuncSeparate: (...values) => { state.blend = values.join(' '); },
		depthMask: value => { state.depthMask = value; },
		depthFunc: value => { state.depthFunc = value; },
		colorMask: (...values) => { state.colorMask = values.map(Number).join(''); },
		cullFace: value => { state.cullFace = value; },
		frontFace: value => { state.frontFace = value; },
		vertexAttribIPointer: (place, size, type, stride, offset) => { state.offset = offset; },
		drawElementsInstanced: (mode, count, type, offset, instances) => {
			const start = state.offset / 4;
			card.draws.push({
				...current.values, defines: [...current.sources.matchAll(/^#define (\w+)$/gm)].map(match => match[1]).filter((name, i, all) => all.indexOf(name) === i),
				count, type, offset, instances: [...card.visible.subarray(start, start + instances)], picture: bound.TEXTURE00, lightmap: bound.TEXTURE01,
				framebuffer: state.framebuffer, blend: state.enabled.has('BLEND') ? state.blend : null, depthMask: state.depthMask, frontFace: state.frontFace,
				depthFunc: state.depthFunc, colorMask: state.colorMask,
				cullFace: state.enabled.has('CULL_FACE') ? state.cullFace : null,
			});
		},
		readPixels: (x, y, width, height, format, type, data) => { data.forEach((_, i) => { data[i] = card.pixel[i % 4]; }); },
	};
	card.gl = new Proxy({}, {
		get: (_, name) => {
			if (name === name.toUpperCase()) {
				return name;
			}
			return functions[name] ?? (/^uniform/.test(name)
				? (location, ...values) => { if (location) { current.values[location] = name.startsWith('uniformMatrix') ? values[1] : values.length === 1 ? values[0] : values; } }
				: () => ({ id: next++ }));
		},
	});
	return card;
}

/** An array is named after its first element, like WebGL does it. */
const uniformsOf = program => [...program.sources.matchAll(/^uniform (?:highp )?\w+ (\w+)(\[\d+\])?;/gm)].map(([, name, size]) => size === undefined ? name : `${name}[0]`);

const environment = { ambient: 3, sky: [0, 0, 0], equator: [0, 0, 0], ground: [0, 0, 0], ambientIntensity: 1, fog: { mode: 0, color: [0.5, 0.6, 0.7], density: 0.01, start: 5, end: 50 } };
const material = values => ({ name: '', shader: '', color: [1, 1, 1, 1], texture: -1, st: [1, 1, 0, 0], blend: [1, 0], cull: 2, depth: true, cutoff: 0, queue: 2000, unlit: false, ...values });
const texture = values => ({ name: '', format: 'RGBA32', w: 512, h: 512, levels: 10, bits: 32, wrap: [0, 0], point: false, encoding: 'color', ...values });

/** A quad with a side of 1 that looks at the camera, with as many submeshes as wanted. */
const quad = (id, values) => ({
	id, vertices: 4, box: Float32Array.of(-0.5, -0.5, 0, 0.5, 0.5, 0), ranges: Int32Array.of(0, 6, 0, 3), uvDensity: Float32Array.of(1, 1),
	positions: Float32Array.of(-0.5, -0.5, 0, 0.5, -0.5, 0, -0.5, 0.5, 0, 0.5, 0.5, 0), normals: null, uv0: Float32Array.of(0, 0, 1, 0, 0, 1, 1, 1), uv1: null, colors: null,
	indices: Uint16Array.of(0, 3, 1, 3, 0, 2), ...values,
});

/**
 * A scene from groups of { mesh, material, places: [[x, y, z, parent]], shown, ... }. Every place is an object with one instance, and
 * they get their numbers in this order. All meshes are quads and are there already.
 */
function create({ groups, materials = [material()], textures = [], lightmaps = [], lights = [], options = {}, card = createCard(), header = {} }) {
	const parents = [];
	const worlds = [];
	const instances = [];
	const instanceFlags = [];
	const made = groups.map(({ places, mesh = 0, material: number = 0, shown = places.length, flag = 0, ...values }) => {
		const first = instances.length / 2;
		for (const [x, y, z, parent = -1, scale = 1] of places) {
			instances.push(parents.length, parents.length);
			instanceFlags.push(flag);
			parents.push(parent);
			worlds.push(values.mirrored ? -scale : scale, 0, 0, x, 0, scale, 0, y, 0, 0, scale, z);
		}
		return { mesh, first, count: places.length, shown, lightmap: -1, mirrored: false, order: 0, parts: [{ submesh: 0, material: number }], ...values };
	});
	const count = parents.length;
	const scene = {
		header: { linear: true, pipeline: 'urp', materials, textures, lightmaps, lights, environment, chunks: [], token: '', ...header },
		count, parents: Int32Array.from(parents), worlds: Float32Array.from(worlds), instances: Int32Array.from(instances), instanceFlags: Uint8Array.from(instanceFlags), groups: made,
		instanceLightmaps: Float32Array.from({ length: 4 * count }, (_, i) => i % 4 < 2 ? 1 : 0), instanceColors: new Uint8Array(4 * count).fill(255),
	};
	const canvas = Object.assign(new EventTarget(), { clientWidth: 800, clientHeight: 600, width: 0, height: 0, getContext: () => card.gl });
	const state = new ViewerState({ texts: '{"context_lost":"It stopped."}' });
	Object.assign(state.options, options);
	const renderer = new Renderer(canvas, state);
	state.setScene(scene);
	renderer.setScene(scene);
	for (const mesh of new Set(made.map(group => group.mesh))) {
		renderer.addMesh(quad(mesh));
	}
	return { card, canvas, state, scene, renderer };
}

const camera = { position: [0, 0, 0], yaw: 0, pitch: 0, fov: Math.PI / 3, height: null };
const flat = { ...camera, height: 5 };
const middle = [400, 300];

test('only what the camera sees is drawn', () => {
	const { card, canvas, renderer } = create({ groups: [{ places: [[0, 0, 10], [0, 0, -10], [100, 0, 10], [0, 40, 10], [0, 0, 4000], [7.9, 0, 10]] }] });

	const result = renderer.draw(camera);

	assert.deepEqual(card.draws.map(({ instances }) => instances), [[0, 5]]);
	assert.deepEqual([result.drawn, result.calls, result.triangles], [2, 1, 4]);
	assert.deepEqual([canvas.width, canvas.height, renderer.dirty], [800, 600, false]);
	assert.equal(renderer.draw({ ...camera, yaw: Math.PI }).drawn, 1);
	assert.equal(renderer.draw(flat).drawn, 3);
});

test('a mesh that is not there yet is not drawn, and its instances come with it', () => {
	const { renderer, scene } = create({ groups: [{ places: [[0, 0, 5]] }] });
	renderer.setScene(scene);
	assert.deepEqual([renderer.draw(camera).drawn, renderer.bounds(0)], [0, null]);

	renderer.addMesh(quad(0));

	assert.equal(renderer.dirty, true);
	assert.equal(renderer.draw(camera).drawn, 1);
});

test('solid things come first by texture, then the ones with holes, then clear ones from far to near, then sprites in their order', () => {
	const materials = [
		material({ texture: 1 }), material({ texture: 0 }), material({ texture: 0, cutoff: 0.5 }), material({ blend: [5, 10], queue: 3000 }), material({ blend: [1, 10], queue: 3000 }),
		material({ blend: [5, 10], queue: 2900 }),
	];
	const { card, renderer } = create({
		materials, textures: [texture(), texture()],
		groups: [
			{ places: [[0, 0, 5]], material: 4, order: 2 }, { places: [[0, 0, 6]], material: 3 }, { places: [[0, 0, 8], [0, 0, 9]], material: 3 }, { places: [[0, 0, 5]], material: 4, order: 1 },
			{ places: [[0, 0, 3]], material: 2 }, { places: [[0, 0, 3]], material: 0 }, { places: [[0, 0, 3]], material: 1 }, { places: [[0, 0, 1]], material: 5 },
		],
	});
	renderer.addTexture({ id: 0, code: 7, width: 1, height: 1, levels: 1, data: new Uint8Array(4) });

	renderer.draw(camera);

	assert.deepEqual(card.draws.map(({ instances }) => instances), [[7], [6], [5], [8], [3, 2], [1], [4], [0]]);
	assert.deepEqual(card.draws.map(({ depthMask }) => depthMask), [true, true, true, false, false, false, false, false]);
	assert.deepEqual(card.draws.map(({ defines }) => defines.join()), ['', '', 'CUTOUT', '', '', '', '', '']);
	assert.deepEqual(card.draws.map(({ uVertexColors }) => uVertexColors), [0, 0, 0, 0, 0, 0, 1, 1]);
});

test('sprites of one call stay in their order, whatever their depth is', () => {
	const { card, renderer } = create({ materials: [material({ blend: [1, 10], cull: 0 })], groups: [{ places: [[0, 0, 5], [0, 0, 9], [0, 0, 7]], order: 1 }] });

	renderer.draw(flat);

	assert.deepEqual(card.draws.map(({ instances }) => instances), [[0, 1, 2]]);
	assert.deepEqual(renderer.pick(flat, ...middle).map(({ object }) => object), [2, 1, 0], 'the last one covers the others');
});

test('between other objects, sprites and texts with the same order cover what is farther away from the camera', () => {
	const materials = [material({ blend: [1, 10], cull: 0 }), material()];
	const { card, renderer } = create({
		materials,
		groups: [
			{ places: [[0, 0, 20], [1, 0, 20], [0, 1, 20], [1, 1, 20], [2, 1, 20]], material: 1 }, { places: [[0, 0, 5]], order: 1 }, { places: [[0, 0, 9]], order: 1 }, { places: [[0, 0, 7]], order: 1 },
			{ places: [[0, 0, 12]], order: 2 },
		],
	});

	renderer.draw(camera);
	const sprites = () => card.draws.map(({ instances }) => instances).filter(([first]) => first > 4).flat();
	assert.deepEqual(sprites(), [6, 7, 5, 8]);
	assert.deepEqual(renderer.pick(camera, ...middle).map(({ object }) => object).slice(0, 4), [8, 5, 7, 6]);

	card.draws.length = 0;
	renderer.draw({ ...camera, position: [0, 0, 15], yaw: Math.PI });
	assert.deepEqual(sprites(), [5, 7, 6, 8], 'from the other side');
});

test('sprites and texts without an order of their own are sorted with the clear things, so glass tints the text behind it', () => {
	const materials = [material({ blend: [5, 10], cull: 0, queue: 3000 }), material()];
	const { card, renderer } = create({
		materials, header: { middle: 2 },
		groups: [
			{ places: [[0, 0, 20], [1, 0, 20], [0, 1, 20], [1, 1, 20], [2, 1, 20]], material: 1 }, { places: [[0, 0, 6]] }, { places: [[0, 0, 9]], order: 2 }, { places: [[0, 0, 3]], order: 2 },
			{ places: [[0, 0, 1]], order: 1 }, { places: [[0, 0, 12]], order: 3 },
		],
	});

	renderer.draw(camera);

	// 5 is the glass, 6 the text behind it and 7 the one in front of it. 8 has a lower order than all of them and 9 a higher one.
	assert.deepEqual(card.draws.map(({ instances }) => instances).filter(([first]) => first > 4).flat(), [8, 6, 5, 7, 9]);
});

test('blending, sides and mirroring come from the scene', () => {
	const materials = [material({ blend: [5, 10] }), material({ blend: [1, 1], cull: 0 }), material({ blend: [1, 10], cull: 1 }), material({ blend: [2, 0] })];
	const { card, renderer } = create({ materials, groups: materials.map((_, i) => ({ places: [[0, 0, 9 - i]], material: i, mirrored: i === 3 })) });

	renderer.draw(camera);

	assert.deepEqual(card.draws.map(({ blend }) => blend), [
		'SRC_ALPHA ONE_MINUS_SRC_ALPHA ONE ONE_MINUS_SRC_ALPHA', 'ONE ONE ONE ONE_MINUS_SRC_ALPHA', 'ONE ONE_MINUS_SRC_ALPHA ONE ONE_MINUS_SRC_ALPHA', 'DST_COLOR ZERO ONE ONE_MINUS_SRC_ALPHA',
	]);
	assert.deepEqual(card.draws.map(({ cullFace }) => cullFace), ['BACK', null, 'FRONT', 'BACK']);
	assert.deepEqual(card.draws.map(({ frontFace }) => frontFace), ['CW', 'CW', 'CW', 'CCW']);
	assert.deepEqual(card.draws.map(({ uPremultiply }) => uPremultiply), [0, 0, 1, 0]);
});

test('each part of a mesh has its own material, and a part without one is grey', () => {
	const { card, renderer } = create({
		materials: [material({ color: [1, 0, 0, 1] })],
		groups: [{ places: [[0, 0, 5]], parts: [{ submesh: 1, material: 0 }, { submesh: 0, material: -1 }, { submesh: 7, material: 0 }] }],
	});

	renderer.draw(camera);

	assert.deepEqual(card.draws.map(({ uColor, count }) => [uColor, count]), [[[0.8, 0.8, 0.8, 1], 6], [[1, 0, 0, 1], 3]]);
});

test('what is hidden by hand is neither drawn nor hit', () => {
	const { renderer, state } = create({ groups: [{ places: [[0, 0, 5], [0, 0, 6, 0]] }] });
	renderer.draw(camera);

	state.toggleHidden(0);

	assert.equal(renderer.dirty, true);
	assert.equal(renderer.draw(camera).drawn, 0);
	assert.deepEqual(renderer.pick(camera, ...middle), []);
});

test('a selected object is marked with everything below it', () => {
	const { card, renderer, state } = create({ groups: [{ places: [[0, 0, 5], [0, 0, 6, 0], [0, 0, 7, 1], [0, 0, 8]] }] });

	state.select(1);
	const result = renderer.draw(camera);

	assert.deepEqual(card.draws.map(({ defines, instances }) => [defines.join(), instances]), [['', [0, 1, 2, 3]], ['CUTOUT,MARK', [1, 2]], ['CUTOUT,MARK', [1, 2]]]);
	assert.deepEqual([result.drawn, result.calls], [4, 3]);
	state.select(-1);
	renderer.draw(camera);
	assert.equal(card.draws.length, 4);
});

test('the mark is a line around the object and not paint on it', () => {
	const { card, renderer, state } = create({ groups: [{ places: [[0, 0, 5]] }, { places: [[100, 0, 5]], mesh: 1 }], options: { light: 'game' } });
	renderer.draw(camera);
	assert.equal(card.shown.length, 1);

	state.select(0);
	renderer.draw(camera);

	const [, picture, whole, seen] = card.draws;
	assert.ok(whole.framebuffer !== picture.framebuffer && whole.framebuffer === seen.framebuffer, 'nothing of it is in the picture');
	assert.deepEqual([whole, seen].map(({ depthFunc, colorMask, depthMask, blend }) => [depthFunc, colorMask, depthMask, blend]), [['ALWAYS', '0100', false, null], ['LEQUAL', '1011', false, null]]);
	assert.deepEqual(card.shown.slice(1).map(({ framebuffer, enabled, uRatio }) => [framebuffer, enabled, uRatio]), [[null, [], undefined], [null, ['BLEND'], 1]], 'it comes over the finished picture');

	renderer.draw(camera);
	assert.equal(card.draws.at(-3).colorMask, '1111', 'the next picture has all colors');
	state.select(1);
	renderer.draw(camera);
	assert.equal(card.shown.length, 6, 'what is not in the picture has no mark');
});

test('the brightness of a picture is measured without the mark, and the background does not count', () => {
	const { card, renderer, state } = create({ groups: [{ places: [[0, 0, 5]] }] });
	state.select(0);
	card.pixel = [3, 5, 0, 255];

	const measured = renderer.measure(camera, 'game');

	assert.deepEqual(card.draws.map(({ defines }) => defines.join()), ['GAME_LIGHT']);
	assert.equal(measured.length, 160 * 120);
	assert.ok(measured.every(value => Math.abs(value - 0.0526) < 0.001), 'the page shows dark places brighter than they are stored');
	assert.equal(state.options.light, 'bright');
	assert.equal(renderer.dirty, true, 'the page still shows the other picture');
	card.pixel = [27, 30, 36, 255];
	assert.ok(renderer.measure(camera, 'game').every(Number.isNaN), 'this is what the card stores for the background');

	const gamma = create({ groups: [{ places: [[0, 0, 5]] }], header: { linear: false } });
	gamma.card.pixel = [51, 102, 0, 255];
	assert.ok(gamma.renderer.measure(camera, 'game').every(value => Math.abs(value - 0.4) < 0.001));
	gamma.card.pixel = [33, 36, 41, 255];
	assert.ok(gamma.renderer.measure(camera, 'game').every(Number.isNaN));
	card.lost = true;
	assert.equal(renderer.measure(camera, 'game').length, 0);
});

test('what the game does not show is only there while it is selected', () => {
	// 0 is shown and has 1, a less detailed version. 2 has nothing itself, but 3 below it is off.
	const { card, renderer, state } = create({ groups: [{ places: [[0, 0, 5], [0, 0, 6, 0], [0, 0, 7]], shown: 1 }, { places: [[0, 0, 8, 2]], mesh: 1, shown: 0 }] });
	const drawn = () => {
		card.draws = [];
		renderer.draw(camera);
		return card.draws.filter(({ defines }) => defines.length === 0).flatMap(({ instances }) => instances);
	};
	assert.deepEqual(drawn(), [0]);

	state.select(0);
	assert.deepEqual(drawn(), [0]);
	state.select(1);
	assert.deepEqual(drawn(), [0, 1]);
	assert.deepEqual(renderer.pick(camera, ...middle).map(({ object }) => object), [0, 1]);
	state.select(2);
	assert.deepEqual(drawn(), [0, 2, 3]);
	state.select(-1);
	assert.deepEqual(drawn(), [0]);
});

test('a linear game blends light and a Gamma game blends colors', () => {
	const groups = [{ places: [[0, 0, 5]] }];
	const { card, renderer } = create({ groups });
	renderer.draw(camera);
	renderer.draw(camera);
	assert.deepEqual(card.storages, ['DEPTH_COMPONENT24 800 600', 'SRGB8_ALPHA8 800 600'], 'the same one is used again');
	assert.ok(card.draws.every(({ framebuffer }) => framebuffer !== null));
	assert.deepEqual(card.shown.map(({ uLinear, framebuffer, enabled }) => [uLinear, framebuffer, enabled]), [[1, null, []], [1, null, []]], 'the page gets the finished picture');

	const gamma = create({ groups, header: { linear: false } });
	gamma.renderer.draw(camera);
	assert.deepEqual([gamma.card.storages[1], gamma.card.shown[0].uLinear], ['RGBA8 800 600', 0]);
});

test('a picture whose pixels are light becomes a color first, but only in a linear game', () => {
	const encodings = ['color', 'linear', 'hdr'];
	const textures = encodings.map(encoding => texture({ encoding }));
	const light = header => {
		const { card, renderer } = create({ header, textures, materials: encodings.map((_, i) => material({ texture: i })), groups: encodings.map((_, i) => ({ places: [[0, 0, 5]], material: i })) });
		textures.forEach((_, id) => renderer.addTexture({ id, code: 7, width: 1, height: 1, levels: 1, data: new Uint8Array(4) }));
		renderer.draw(camera);
		return card.draws.map(({ uLightPicture }) => uLightPicture);
	};

	assert.deepEqual(light({ linear: true }), [0, 1, 1]);
	assert.deepEqual(light({ linear: false }), [0, 0, 0]);
});

test('a click gives every object under it, the first one first', () => {
	const { renderer } = create({ groups: [{ places: [[0, 0, 9], [0, 0, 5], [3, 0, 5]] }, { places: [[0, 0, 7]], mesh: 1, mirrored: true }] });
	renderer.draw(camera);

	assert.deepEqual(renderer.pick(camera, ...middle).map(({ object, distance }) => [object, +distance.toFixed(3)]), [[1, 5], [3, 7], [0, 9]]);
	assert.deepEqual(renderer.pick(camera, 5, 5), []);
	renderer.draw({ ...camera, yaw: Math.PI });
	assert.deepEqual(renderer.pick(camera, ...middle), []);
});

test('a click goes through a hole and through what is completely clear', () => {
	const { card, renderer } = create({
		materials: [material({ texture: 0, cutoff: 0.5 }), material({ texture: 0, blend: [5, 10] }), material()], textures: [texture()],
		groups: [{ places: [[0, 0, 5]] }, { places: [[0, 0, 6]], material: 1 }, { places: [[0, 0, 7]], material: 2 }],
	});
	const hit = () => renderer.pick(camera, 410, 290).map(({ object }) => object);
	renderer.draw(camera);
	card.pixel = [255, 255, 255, 0];
	assert.deepEqual(hit(), [2], 'the others are not in the picture yet');

	renderer.addTexture({ id: 0, code: 7, width: 4, height: 4, levels: 1, data: new Uint8Array(64) });

	assert.deepEqual(hit(), [2]);
	card.pixel = [255, 255, 255, 100];
	assert.deepEqual(hit(), [1, 2]);
	card.pixel = [255, 255, 255, 128];
	assert.deepEqual(hit(), [0, 1, 2]);
});

test('the upper one of two sprites at the same place is hit first', () => {
	const materials = [material({ blend: [1, 10], cull: 0 })];
	const { renderer } = create({ materials, groups: [{ places: [[0, 0, 5]], order: 2 }, { places: [[0, 0, 5]], order: 1 }, { places: [[0, 0, 5]], order: 3 }] });
	renderer.draw(flat);

	assert.deepEqual(renderer.pick(flat, ...middle).map(({ object }) => object), [2, 0, 1]);
});

test('vertices in the world are drawn without a matrix', () => {
	const { card, renderer, scene } = create({ groups: [{ places: [[50, 0, 0]] }] });
	scene.instances[1] = -1;
	renderer.setScene(scene);
	renderer.addMesh(quad(0));

	assert.equal(renderer.draw({ ...camera, position: [0, 0, -5] }).drawn, 1);
	assert.deepEqual(renderer.pick({ ...camera, position: [0, 0, -5] }, ...middle), [{ object: 0, distance: 5 }]);
	assert.deepEqual([...card.tables.findLast(({ width }) => width === 2000).data.subarray(0, 12)], [1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0]);
});

test('what has its shape from its picture waits for it, and everything else is there at once', () => {
	const materials = [material({ texture: 0 }), material({ texture: 0, cutoff: 0.5 }), material({ texture: 0, blend: [5, 10] }), material({ texture: 0 }), material({ blend: [5, 10] })];
	const { card, renderer } = create({
		materials, textures: [texture()], groups: [0, 1, 2, 3, 4].map(number => ({ places: [[0, 0, 5 + number]], material: number, order: number === 3 ? 1 : 0 })),
	});
	const drawn = () => {
		card.draws.length = 0;
		renderer.draw(camera);
		return card.draws.flatMap(({ instances }) => instances);
	};
	const hits = () => renderer.pick(camera, ...middle).map(({ object }) => object).sort();

	assert.deepEqual([drawn(), hits()], [[0, 4], [0, 4]]);

	renderer.addTexture({ id: 0, code: 7, width: 1, height: 1, levels: 1, data: new Uint8Array(4) });
	assert.deepEqual([drawn().sort(), hits()], [[0, 1, 2, 3, 4], [0, 1, 2, 3, 4]]);
});

test('what waits for a picture that never comes is drawn without one', () => {
	const { renderer, state } = create({ materials: [material({ texture: 0, blend: [5, 10] })], textures: [texture()], groups: [{ places: [[0, 0, 5]] }] });
	state.select(0);
	assert.equal(renderer.draw(camera).calls, 0);

	renderer.skipTexture(0);

	assert.equal(renderer.dirty, true);
	assert.equal(renderer.draw(camera).calls, 3);
});

test('a texture needs as many pixels as it has on the screen', () => {
	const { renderer } = create({
		materials: [material({ texture: 0 }), material({ texture: 1, st: [4, 4, 0, 0] })], textures: [texture(), texture(), texture()], options: { light: 'bright' },
		groups: [{ places: [[0, 0, 10.7071], [0, 0, 20]] }, { places: [[0, 0, 10.7071]], material: 1 }],
	});

	const { wanted } = renderer.draw(camera);

	// One unit has 300 / tan(30 degrees) pixels at a distance of 1. The closest point of the sphere counts.
	const pixels = 300 / Math.tan(Math.PI / 6) / 10;
	assert.ok(Math.abs(wanted[0] - pixels) < 0.01 && Math.abs(wanted[1] - pixels / 4) < 0.01, wanted);
	assert.equal(wanted[2], 0);
	assert.deepEqual([...renderer.draw({ ...camera, yaw: Math.PI }).wanted], [0, 0, 0]);
	assert.ok(Math.abs(renderer.draw(flat).wanted[0] - 60) < 0.01);
});

test('the pictures of letters need more pixels than the screen, or small letters lose their thin parts', () => {
	const text = { picture: 'distance', size: [512, 256], slope: 0.05, weights: [0, 0], softness: 0 };
	const { renderer } = create({
		materials: [material({ texture: 0 }), material({ texture: 1, text })], textures: [texture(), texture()], options: { light: 'bright' },
		groups: [{ places: [[0, 0, 10.7071]] }, { places: [[0, 0, 10.7071]], material: 1 }],
	});

	const { wanted } = renderer.draw(camera);

	assert.ok(Math.abs(wanted[1] - 4 * wanted[0]) < 0.01, wanted);
});

test('a large thing next to the camera needs what its closest place needs, not more', () => {
	const { renderer } = create({ materials: [material({ texture: 0 })], textures: [texture()], groups: [{ places: [[0, -8, 0, -1, 100]] }] });

	const { wanted } = renderer.draw({ ...camera, position: [0, 0, -10] });

	assert.ok(Math.abs(wanted[0] - 100 * 300 / Math.tan(Math.PI / 6) / 10) < 1, wanted);
});

test('light maps are only wanted for the light of the game, and take the place of ambient light and baked suns', () => {
	const lights = [{ object: 0, type: 'directional', color: [1, 1, 1], intensity: 1, range: 0, angles: [0, 0], baked: true }];
	const { card, renderer, state } = create({
		groups: [{ places: [[0, 0, 5]], lightmap: 0 }, { places: [[0, 0, 5]] }], textures: [texture({ encoding: 'rgbm' })], lightmaps: [0], lights,
	});
	assert.equal(renderer.draw(camera).wanted[0], 0);

	state.setOption('light', 'game');
	card.draws = [];
	assert.ok(renderer.draw(camera).wanted[0] > 50);
	const light = () => card.draws.map(({ uLightmapKind, uSunColors }) => [uLightmapKind, uSunColors[0]]);
	assert.deepEqual(light(), [[0, 0], [0, 1]]);
	renderer.addTexture({ id: 0, code: 7, width: 4, height: 4, levels: 1, data: new Uint8Array(64) });
	card.draws = [];
	renderer.draw(camera);
	assert.deepEqual(light(), [[2, 0], [0, 1]]);
});

test('a shader that only knows light maps gets no other light', () => {
	const { card, renderer } = create({
		materials: [material({ baked: true }), material({ baked: false })], options: { light: 'game' }, groups: [{ places: [[0, 0, 5]] }, { places: [[0, 0, 6]], material: 1 }],
	});

	renderer.draw(camera);

	assert.deepEqual(card.draws.map(({ uOnlyBaked }) => uOnlyBaked), [1, 0]);
	assert.match(fragmentShader, /if \(uOnlyBaked\) \{\s+return uLightmapKind > 0 \? baked\(\) : vec3\(1\.0\);/, 'without a light map it shows its picture as it is');
});

test('a mesh without a second place in the picture uses the first one for its light map', () => {
	const wantedWith = values => {
		const { renderer } = create({ groups: [{ places: [[0, 0, 5]], lightmap: 0 }], textures: [texture()], lightmaps: [0], options: { light: 'game' } });
		renderer.addMesh(quad(0, values));
		return renderer.draw(camera).wanted[0];
	};
	const quarter = Float32Array.of(0, 0, 0.25, 0, 0, 0.25, 0.25, 0.25);

	assert.ok(wantedWith({ uv0: quarter }) > 50);
	assert.equal(wantedWith({ uv0: quarter }), wantedWith({ uv1: quarter }));
	assert.equal(wantedWith({ uv0: quarter }), 4 * wantedWith({ uv0: null }));
});

test('lamps are chosen once and not again when the camera moves', () => {
	const lamp = (object, intensity) => ({ object, type: 'point', color: [1, 1, 1], intensity, range: 20, angles: [0, 0], baked: false });
	const { card, renderer } = create({ groups: [{ places: [[0, 0, 5], [0, 0, 9]] }], lights: [lamp(0, 1), lamp(1, 100)], options: { light: 'game' } });

	renderer.draw(camera);
	const tables = card.tables.length;
	for (let i = 0; i < 10; i++) {
		renderer.draw({ ...camera, position: [0, 0, i] });
	}

	assert.equal(card.tables.length, tables);
	const { internal, data } = card.tables.at(-2);
	assert.equal(internal, 'RGBA16UI');
	assert.deepEqual([...data.subarray(0, 3)], [0, 1, noLamp]);
	assert.deepEqual([...data.subarray(8, 11)], [1, 0, noLamp]);
	assert.deepEqual(card.draws[0].defines, ['GAME_LIGHT']);
});

test('fog is only there when somebody wants it, and does not add light to what is only light', () => {
	const header = { environment: { ...environment, fog: { ...environment.fog, mode: 1 } }, linear: false };
	const { card, renderer, state } = create({ header, materials: [material(), material({ blend: [1, 1] })], groups: [{ places: [[0, 0, 5]] }, { places: [[0, 0, 5]], material: 1 }] });
	renderer.draw(camera);
	assert.deepEqual(card.draws.map(({ uFog }) => uFog), [0, 0]);

	card.draws = [];
	state.setOption('fog', true);
	renderer.draw(camera);

	assert.deepEqual(card.draws.map(({ uFog, uFogColor }) => [uFog, uFogColor]), [[1, [0.5, 0.6, 0.7]], [1, [0, 0, 0]]]);
});

test('the place of an object covers everything below it that the game shows', () => {
	const { renderer } = create({ groups: [{ places: [[0, 0, 0], [10, 0, 0, 0], [500, 0, 0, 0], [900, 0, 0]], shown: 2 }] });

	const { center, radius } = renderer.bounds(0);

	assert.deepEqual(center, [5, 0, 0]);
	assert.ok(Math.abs(radius - 5.7071) < 0.001);
	assert.deepEqual(renderer.bounds(2).center, [500, 0, 0]);
});

test('a texture whose data does not fit is refused, and a new one takes the place of the old one', () => {
	const { card, renderer, scene } = create({ groups: [{ places: [[0, 0, 5]] }], materials: [material({ texture: 0 })], textures: [texture()] });
	const add = values => renderer.addTexture({ id: 0, code: 7, width: 2, height: 2, levels: 2, data: new Uint8Array(20), ...values });

	assert.throws(() => add({ data: new Uint8Array(19) }), /19 bytes/);
	assert.throws(() => add({ code: 1, width: 2, height: 2, levels: 1, data: new Uint8Array(8) }), /2 x 2 pixels/);
	assert.throws(() => add({ levels: 0, data: new Uint8Array(0) }), /0 levels/);
	assert.throws(() => add({ code: 99 }), /cannot read/);
	add({ code: 3, width: 8, height: 4, levels: 4, data: new Uint8Array(16 * 5) });
	renderer.draw(camera);
	const old = card.draws.at(-1).picture;
	add();
	renderer.draw(camera);
	assert.ok(card.deleted.includes(old));
	assert.notEqual(card.draws.at(-1).picture, old);
	assert.equal(scene.header.textures.length, 1);
});

test('after the graphics card was lost the meshes come back and the textures are asked for', () => {
	const { card, canvas, renderer, state } = create({ groups: [{ places: [[0, 0, 5]] }] });
	let asked = 0;
	renderer.onTexturesLost = () => asked++;
	const lose = () => {
		const event = new Event('webglcontextlost', { cancelable: true });
		canvas.dispatchEvent(event);
		card.lost = true;
		return event.defaultPrevented;
	};

	assert.equal(lose(), true);
	assert.equal(renderer.draw(camera).drawn, 0);
	card.lost = false;
	canvas.dispatchEvent(new Event('webglcontextrestored'));

	assert.deepEqual([asked, renderer.dirty, renderer.draw(camera).drawn, state.problems], [1, true, 1, []]);
	assert.equal(lose(), false);
	assert.deepEqual(state.problems, [{ kind: 'context_lost', text: 'It stopped.', object: -1 }]);
});

test('a browser without WebGL 2 is an error with its own code', () => {
	const canvas = { getContext: () => null };

	assert.throws(() => new Renderer(canvas, new ViewerState()), { code: 'no-webgl' });
});

test('the formats are the ones that the card has', () => {
	const card = createCard();
	assert.equal(create({ groups: [{ places: [] }], card }).renderer.formats, 's3tc,rgtc,bptc');
	assert.equal(create({ groups: [{ places: [] }], card: Object.assign(createCard(), { extensions: false }) }).renderer.formats, '');
});

/** A material for letters, like the one of a font with a line and a shadow around its letters. */
const letters = (values, look) => material({
	blend: [1, 10], cull: 0, queue: 3000, unlit: true, texture: 0, st: [2, 2, 3, 3], ...values,
	text: { picture: 'distance', size: [512, 256], slope: 0.05, weights: [0.1, 0.2], softness: 0.3, ...look },
});
const picture = id => ({ id, code: 7, width: 4, height: 4, levels: 1, data: new Uint8Array(64) });

test('letters have their own program, always with the colors of their vertices', () => {
	const line = { color: [1, 0, 0, 1], width: 0.25 };
	const shadow = { color: [0, 0, 1, 0.5], offset: [0.01, -0.02], weight: 0.4, softness: 0.6, inner: true };
	const { card, renderer } = create({
		materials: [material(), letters(), letters({ color: [0, 1, 0, 1] }, { outline: line, shadow }), letters({}, { picture: 'cover' })], textures: [texture()],
		groups: [{ places: [[0, 0, 9]] }, { places: [[0, 0, 8]], material: 1 }, { places: [[0, 0, 7]], material: 2 }, { places: [[0, 0, 6]], material: 3 }],
	});
	renderer.addTexture(picture(0));
	renderer.draw(camera);

	const [wall, plain, lined, cover] = card.draws;
	assert.deepEqual(card.draws.map(({ defines, uVertexColors }) => [defines, uVertexColors]), [[[], 0], [['LETTERS'], 1], [['LETTERS'], 1], [['LETTERS'], 1]]);
	assert.equal(wall.uLetterSize, undefined);
	assert.deepEqual([plain.uLetterPicture, plain.uLetterSize, plain.uLetterSlope, plain.uLetterWeights, plain.uLetterSoftness], [0, [512, 256], 0.05, [0.1, 0.2], 0.3]);
	assert.deepEqual([plain.uOutlineWidth, plain.uShadowColor], [0, [0, 0, 0, 0]], 'nothing is left from another material');
	assert.deepEqual([lined.uOutlineWidth, lined.uOutlineColor, lined.uColor], [0.25, [1, 0, 0, 1], [0, 1, 0, 1]]);
	assert.deepEqual([lined.uShadowColor, lined.uShadowOffset, lined.uShadowWeight, lined.uShadowSoftness, lined.uShadowInner], [[0, 0, 1, 0.5], [0.01, -0.02], 0.4, 0.6, 1]);
	assert.deepEqual([cover.uLetterPicture, cover.uOutlineWidth], [1, 0]);
	assert.deepEqual(plain.uTiling, [1, 1, 0, 0], 'the place in the picture is exact already');
	assert.deepEqual([plain.blend, plain.depthMask, plain.uPremultiply], ['ONE ONE_MINUS_SRC_ALPHA ONE ONE_MINUS_SRC_ALPHA', false, 1]);
});

test('letters without blending are cut out and never fill their area', () => {
	const { card, renderer } = create({ materials: [letters({ blend: [1, 0] }), letters({ blend: [1, 0], cutoff: 0.7 })], textures: [texture()], groups: [{ places: [[0, 0, 5]] }, { places: [[0, 0, 6]], material: 1 }] });
	renderer.addTexture(picture(0));
	renderer.draw(camera);

	assert.deepEqual(card.draws.map(({ defines, uCutoff }) => [defines, uCutoff]), [[['CUTOUT', 'LETTERS'], 0.5], [['CUTOUT', 'LETTERS'], 0.7]]);
});

test('a text is there with all of its letters or not at all', () => {
	const { card, renderer } = create({
		materials: [letters(), letters({ texture: 1 }), letters({ texture: -1 })], textures: [texture(), texture()],
		groups: [{ places: [[0, 0, 5]], parts: [{ submesh: 0, material: 0 }, { submesh: 1, material: 1 }] }, { places: [[0, 0, 6]], material: 2 }],
	});
	const drawn = () => {
		card.draws.length = 0;
		renderer.draw(camera);
		return card.draws.length;
	};
	renderer.addTexture(picture(0));
	assert.equal(drawn(), 0, 'the second picture is not there');
	assert.deepEqual(renderer.pick(camera, ...middle), []);
	renderer.skipTexture(1);
	assert.equal(drawn(), 0, 'white areas would be worse than nothing');
	renderer.addTexture(picture(1));
	assert.equal(drawn(), 2);
});

test('a click on the area of a letter is enough, and the mark has the shape of the letters', () => {
	const { card, state, renderer } = create({ materials: [letters(), material()], textures: [texture()], groups: [{ places: [[0, 0, 5]] }, { places: [[0, 0, 5.01]], material: 1, mesh: 1 }] });
	renderer.addTexture(picture(0));
	renderer.draw(camera);
	card.pixel = [255, 255, 255, 0];
	assert.deepEqual(renderer.pick(camera, 410, 290).map(({ object }) => object), [0, 1], 'the text before the board');

	card.draws.length = 0;
	state.select(0);
	renderer.draw(camera);
	const mark = card.draws.at(-1);
	assert.deepEqual([mark.defines, mark.uCutoff, mark.uLetterSlope], [['CUTOUT', 'MARK', 'LETTERS'], 0.02, 0.05]);
});
