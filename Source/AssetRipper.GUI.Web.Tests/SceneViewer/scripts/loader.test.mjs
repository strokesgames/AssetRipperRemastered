import assert from 'node:assert/strict';
import { afterEach, beforeEach, mock, test } from 'node:test';
import { Loader, chooseTextures, chooseVictims, estimateBytes, packSmall, sizeFor } from './scene_viewer_loader.js';
import { ViewerState } from './scene_viewer_state.js';

const texts = { gone: 'It is gone.', offline: 'No answer.', limit: '{0} of {1} parts', text_picture: 'No letters.' };
const texture = (side, values) => ({ name: 'Brick', format: 'BC7', w: side, h: side, levels: 10, bits: 8, wrap: [0, 0], point: false, encoding: 'color', ...values });
const there = values => ({ size: 64, bytes: 5461, coming: 0, seen: 0, best: false, busy: false, failed: false, ...values });

/** Makes answers in the format of the program. */
function answer(...sections) {
	const parts = [Int32Array.of(0x56535241, 1)];
	for (const [kind, ...arrays] of sections) {
		const length = arrays.reduce((sum, array) => sum + array.byteLength, 0);
		parts.push(Int32Array.of(kind, length), ...arrays, new Uint8Array((8 - length % 8) % 8));
	}
	const result = new Uint8Array(parts.reduce((sum, part) => sum + part.byteLength, 0));
	parts.reduce((at, part) => {
		result.set(new Uint8Array(part.buffer), at);
		return at + part.byteLength;
	}, 0);
	return result;
}

/** A mesh without vertices. */
const meshSection = id => [20, Int32Array.of(id, 0, 0, 0, 0, 0), new Float32Array(6)];
/** One byte for each pixel, because the test has no pictures. */
const textureSection = (id, side, best) => [30, Int32Array.of(id, 7, side, side, 1, side * side, best, 0), new Uint8Array(side * side)];
const problem = (kind, id, reason) => [kind, Int32Array.of(id), new TextEncoder().encode(reason)];

/**
 * A scene with one chunk for each list of meshes. Mesh i belongs to object i, and material i has texture i. respond(name, parameters,
 * attempt) replaces an answer.
 */
function create({ chunks = [[0]], notShown = 0, textures = [], lightmaps = 0, respond = () => undefined, bytes = 1000, parents }) {
	const asked = [];
	const meshes = chunks.flat();
	const scene = {
		count: meshes.length, parents: parents ?? new Int32Array(meshes.length).fill(-1), instances: Int32Array.from(meshes.flatMap((_, i) => [i, i])), instanceFlags: new Uint8Array(meshes.length),
		groups: meshes.map((mesh, i) => ({ mesh, first: i, count: 1, shown: chunks.findIndex(list => list.includes(mesh)) < chunks.length - notShown ? 1 : 0, lightmap: -1, parts: [{ submesh: 0, material: i }] })),
		header: {
			token: 'abc', textures, chunks: chunks.map((list, i) => ({ bytes, shown: i < chunks.length - notShown, meshes: list })),
			materials: textures.slice(0, textures.length - lightmaps).map((_, i) => ({ texture: i })),
		},
	};
	const counts = new Map();
	globalThis.fetch = async (url, { signal }) => {
		const { pathname, searchParams } = new URL(url, 'http://127.0.0.1');
		const name = pathname.split('/').pop();
		const { Path, Token, Formats, ...parameters } = Object.fromEntries(searchParams);
		const key = JSON.stringify(parameters);
		counts.set(key, (counts.get(key) ?? 0) + 1);
		asked.push(name === 'Geometry.bin' ? `chunk ${parameters.Chunk}` : `${parameters.Ids} in ${parameters.Size}`);
		running.now++;
		running.most = Math.max(running.most, running.now);
		await new Promise(resolve => setTimeout(resolve, 20));
		running.now--;
		signal.throwIfAborted();
		const own = respond(name, parameters, counts.get(key));
		if (own instanceof Error) {
			throw own;
		}
		if (own?.status !== undefined) {
			return new Response(own.text, { status: own.status });
		}
		const sections = name === 'Geometry.bin'
			? chunks[parameters.Chunk].map(meshSection)
			: parameters.Ids.split(',').map(Number).map(id => textureSection(id, Math.min(+parameters.Size, textures[id].w), +parameters.Size >= textures[id].w ? 1 : 0));
		return new Response(own ?? answer(...sections));
	};
	const running = { now: 0, most: 0 };
	const added = [];
	const renderer = {
		formats: 's3tc,bptc', skipped: [], addMesh: ({ id }) => added.push(`mesh ${id}`), addTexture: ({ id, width }) => added.push(`texture ${id} ${width}`),
		skipTexture(id) { this.skipped.push(id); },
	};
	const state = new ViewerState({ query: 'Path=x', texts: JSON.stringify(texts) });
	state.setScene(scene);
	const loader = new Loader(state, renderer);
	return { loader, renderer, state, asked, added, running };
}

const realFetch = globalThis.fetch;

beforeEach(() => mock.timers.enable({ apis: ['setTimeout'] }));

afterEach(() => {
	mock.timers.reset();
	globalThis.fetch = realFetch;
});

/** Lets time go by, and everything that waits for an answer goes on. */
async function pass(milliseconds) {
	for (let i = 0; i < milliseconds; i += 10) {
		mock.timers.tick(10);
		for (let k = 0; k < 30; k++) {
			await new Promise(resolve => setImmediate(resolve));
		}
	}
}

test('the first part comes alone, then parts and small textures, three at a time', async () => {
	const { loader, asked, added, running } = create({ chunks: [[0], [1, 2], [3], [4], [5]], notShown: 1, textures: Array.from({ length: 20 }, () => texture(1024)) });

	loader.start();
	await pass(10);
	assert.deepEqual(asked, ['chunk 0']);
	await pass(10);
	assert.deepEqual(asked.map(text => text.replace(/,.*,/, '..')), ['chunk 0', '0..15 in 64', 'chunk 1', '16..19 in 64']);
	await pass(100);

	assert.deepEqual(asked.slice(4), ['chunk 2', 'chunk 3']);
	assert.equal(running.most, 3);
	assert.deepEqual(added.filter(name => name.startsWith('mesh')), ['mesh 0', 'mesh 1', 'mesh 2', 'mesh 3', 'mesh 4']);
	assert.deepEqual(loader.progress, { meshes: [5, 5], textures: [20, 20], letters: [0, 0] });
});

test('the picture says which textures come again, every 0.4 seconds and never larger than they are', async () => {
	const { loader, asked } = create({ textures: [texture(2048), texture(200), texture(2048), texture(2048)] });
	loader.start();
	await pass(100);
	asked.length = 0;

	loader.update([300, 5000, 0, 64]);
	await pass(390);
	assert.deepEqual(asked, []);
	await pass(100);
	assert.deepEqual(asked.sort(), ['0 in 512', '1 in 256']);

	loader.update([300, 5000, 0, 64]);
	await pass(500);
	assert.equal(asked.length, 2);
});

test('light maps come only when somebody wants them', async () => {
	const { loader, asked } = create({ textures: [texture(128), texture(2048)], lightmaps: 1 });
	loader.start();
	await pass(100);
	assert.deepEqual(asked, ['chunk 0', '0 in 64']);
	assert.deepEqual(loader.progress.textures, [1, 1]);

	loader.update([10, 700]);
	await pass(500);
	assert.deepEqual(asked.slice(2), ['1 in 1024']);
});

test('a failed request is tried twice more', async () => {
	const { loader, state, asked, added } = create({ respond: (name, _, attempt) => attempt < 3 ? { status: 500, text: 'Not now.' } : undefined });

	loader.start();
	await pass(3000);

	assert.equal(asked.length, 3);
	assert.deepEqual([added, state.problems], [['mesh 0'], []]);
});

test('after three failures the meshes are problems, and the rest goes on', async () => {
	const { loader, state, asked, added } = create({ chunks: [[0, 1], [2]], respond: (name, { Chunk }) => Chunk === '0' ? { status: 500, text: 'The file is damaged.' } : undefined });

	loader.start();
	await pass(3000);

	assert.deepEqual(asked, ['chunk 0', 'chunk 0', 'chunk 0', 'chunk 1']);
	assert.deepEqual(state.problems, [{ kind: 'mesh', text: 'The file is damaged.', object: 0 }, { kind: 'mesh', text: 'The file is damaged.', object: 1 }]);
	assert.deepEqual([added, loader.progress.meshes], [['mesh 2'], [3, 3]]);
});

test('a request that the program calls wrong is not repeated', async () => {
	const { loader, state, asked } = create({ respond: () => ({ status: 404, text: 'There is no such part.' }) });

	loader.start();
	await pass(3000);

	assert.equal(asked.length, 1);
	assert.equal(state.problems.length, 1);
});

test('an answer that is cut off is loaded again', async () => {
	const { loader, state, added } = create({ respond: (name, _, attempt) => attempt === 1 ? answer(meshSection(0)).slice(0, 30) : undefined });

	loader.start();
	await pass(3000);

	assert.deepEqual([added, state.problems], [['mesh 0'], []]);
});

test('nothing is asked any more when the scene is gone', async () => {
	const { loader, state, asked } = create({ chunks: [[0], [1], [2], [3], [4], [5]], respond: (name, { Chunk }) => Chunk > 0 ? { status: 410, text: 'Old.' } : undefined });

	loader.start();
	await pass(3000);
	loader.update([]);
	await loader.needObject(5);
	await pass(500);

	assert.deepEqual(asked, ['chunk 0', 'chunk 1', 'chunk 2', 'chunk 3']);
	assert.deepEqual(state.problems, [{ kind: 'gone', text: 'It is gone.', object: -1 }]);
});

test('a program that does not answer is one problem and not one for each mesh', async () => {
	const { loader, state, asked } = create({ chunks: [[0], [1, 2], [3], [4]], respond: (name, { Chunk }) => Chunk > 0 ? new TypeError('Failed to fetch') : undefined });

	loader.start();
	await pass(3000);

	assert.equal(asked.filter(name => name === 'chunk 1').length, 3);
	assert.deepEqual(state.problems, [{ kind: 'offline', text: 'No answer.', object: -1 }]);
});

test('what cannot be read is a problem of the object that has it', async () => {
	const { loader, state, asked, added } = create({
		chunks: [[0], [1]], textures: [texture(64), texture(64, { name: 'Wood' })],
		respond: (name, { Chunk }) => name === 'Textures.bin' ? answer(textureSection(0, 64, 1), problem(31, 1, 'No data.')) : Chunk === '1' ? answer(problem(21, 1, 'Too short.')) : undefined,
	});

	loader.start();
	await pass(100);
	loader.update([64, 900]);
	await pass(500);

	assert.deepEqual(state.problems.sort((a, b) => a.kind.localeCompare(b.kind)), [{ kind: 'mesh', text: 'Too short.', object: 1 }, { kind: 'texture', text: 'Wood: No data.', object: 1 }]);
	assert.equal(asked.length, 3);
	assert.deepEqual(added, ['mesh 0', 'texture 0 64']);
	assert.deepEqual(loader.progress, { meshes: [2, 2], textures: [2, 2], letters: [0, 0] });
});

test('a texture that the graphics card refuses is a problem and is not asked for again', async () => {
	const { loader, renderer, state, asked } = create({ textures: [texture(2048)] });
	renderer.addTexture = () => {
		throw new Error('It does not fit.');
	};

	loader.start();
	await pass(100);
	loader.update([900]);
	await pass(500);

	assert.deepEqual(state.problems, [{ kind: 'texture', text: 'Brick: It does not fit.', object: 0 }]);
	assert.deepEqual(renderer.skipped, [0]);
	assert.equal(asked.length, 2);
});

test('the parts for a selected object that is off come only when they are needed, and first', async () => {
	const { loader, asked } = create({ chunks: [[0], [1], [2], [3], [4], [5]], notShown: 2, parents: Int32Array.of(-1, 0, -1, -1, 3, -1) });
	loader.start();
	await pass(10);
	let ready = false;
	loader.needObject(5).then(() => {
		ready = true;
	});
	await pass(10);
	assert.deepEqual(asked.slice(0, 2), ['chunk 0', 'chunk 5']);
	await pass(100);
	assert.equal(ready, true);
	assert.ok(!asked.includes('chunk 4'));

	// 3 is shown, so 4 below it stays away until it is selected itself.
	await loader.needObject(3);
	assert.ok(!asked.includes('chunk 4'));
	loader.needObject(4);
	loader.needObject(4);
	await pass(50);
	assert.equal(asked.filter(name => name === 'chunk 4').length, 1);
});

test('very much geometry stops in the middle until somebody wants the rest', async () => {
	const { loader, state, asked } = create({ chunks: [[0], [1], [2], [3]], bytes: 400 * 1024 * 1024 });

	loader.start();
	await pass(100);
	assert.deepEqual(asked, ['chunk 0', 'chunk 1']);
	assert.deepEqual(state.problems, [{ kind: 'limit', text: '2 of 4 parts', object: -1 }]);
	assert.deepEqual(loader.progress.meshes, [2, 2]);

	loader.loadRest();
	await pass(100);
	assert.equal(asked.length, 4);
	assert.equal(state.problems.length, 1);
});

test('all textures come again when the graphics card has lost them, except the ones that nobody can read', async () => {
	const { loader, renderer, state, asked } = create({
		textures: [texture(2048), texture(2048)], respond: (name, { Size }) => name === 'Textures.bin' && Size === '64' ? answer(textureSection(0, 64, 0), problem(31, 1, 'No data.')) : undefined,
	});
	loader.start();
	await pass(100);
	loader.update([900]);
	await pass(500);
	asked.length = 0;

	renderer.onTexturesLost();
	await pass(100);

	assert.deepEqual(asked, ['0 in 64', '0 in 1024']);
	assert.equal(state.problems.length, 1);
});

test('textures that nobody has seen for the longest time make room', async () => {
	const { loader, state, asked, added } = create({ textures: [texture(1024), texture(1024), texture(1024)] });
	state.setOption('textureBudget', 3);
	loader.start();
	await pass(100);
	loader.update([1024, 0, 0]);
	await pass(500);
	loader.update([0, 1024, 0]);
	await pass(500);
	asked.length = 0;

	loader.update([0, 0, 1024]);
	await pass(500);

	assert.deepEqual(asked, ['0 in 64', '2 in 1024']);
	assert.equal(added.at(-1), 'texture 2 1024');
});

test('sizes are powers of two between 64 and the original', () => {
	assert.deepEqual([0, 64, 65, 500, 1024, 1025, 1e9, NaN].map(pixels => sizeFor({ w: 1024, h: 16 }, pixels)), [64, 64, 128, 512, 1024, 1024, 1024, 64]);
	assert.equal(sizeFor({ w: 10, h: 1000 }, 5000), 1024);
	assert.equal(estimateBytes({ w: 1024, h: 512, bits: 4, levels: 1 }, 256), 256 * 128 / 2);
	assert.equal(estimateBytes({ w: 1024, h: 512, bits: 8, levels: 11 }, 5000), 1024 * 512 * 4 / 3);
});

test('the textures with the most pixels for each byte come first, all in one size', () => {
	const textures = [texture(2048), texture(2048, { bits: 4 }), texture(2048), texture(2048), texture(2048), texture(2048)];
	const have = [there(), there(), there({ size: 512 }), there({ busy: true }), there({ best: true }), there()];

	assert.deepEqual(chooseTextures(textures, have, [512, 400, 500, 500, 500, 0], Infinity), { ids: [1, 0], size: 512 });
	assert.deepEqual(chooseTextures(textures, have, [2000, 0, 0, 0, 0, 0], Infinity), { ids: [0], size: 2048 });
	assert.equal(chooseTextures(textures, have, [64, 10, 512, 0, 0, 0], Infinity), null);
});

test('an answer has at most 4 MB, but one texture alone can be larger', () => {
	const textures = Array.from({ length: 10 }, () => texture(1024));
	const have = textures.map(() => there());

	assert.equal(chooseTextures(textures, have, textures.map(() => 1000), Infinity).ids.length, 2);
	assert.deepEqual(chooseTextures([texture(8192)], [there()], [8000], Infinity), { ids: [0], size: 8192 });
	assert.deepEqual(packSmall(textures, [3, 4, 5]), [[3, 4, 5]]);
	const many = Array.from({ length: 130 }, () => texture(64, { levels: 1 }));
	assert.deepEqual(packSmall(many, many.map((_, i) => i)).map(({ length }) => length), [16, 16, 16, 16, 16, 16, 16, 16, 2]);
	assert.deepEqual(packSmall([], []), []);
});

test('a texture that does not fit any more comes smaller or not at all', () => {
	const textures = [texture(4096)];
	const megabytes = 1024 * 1024;

	assert.deepEqual(chooseTextures(textures, [there()], [4000], 6 * megabytes), { ids: [0], size: 2048 });
	assert.equal(chooseTextures(textures, [there()], [4000], 1000), null);
});

test('only what is not in the picture goes, the longest unseen first', () => {
	const textures = Array.from({ length: 5 }, () => texture(1024));
	const big = { size: 1024, bytes: 1400000 };
	const have = [there({ ...big, seen: 5 }), there({ ...big, seen: 2 }), there({ ...big, seen: 1 }), there({ seen: 0 }), there({ ...big, seen: 0, busy: true })];

	assert.deepEqual(chooseVictims(textures, have, [0, 0, 900, 0, 0], 1), [1]);
	assert.deepEqual(chooseVictims(textures, have, [0, 0, 0, 0, 0], 2000000), [2, 1]);
	assert.deepEqual(chooseVictims(textures, have, [0, 0, 0, 0, 0], 1e9), [2, 1, 0]);
});

/** Changes the materials of a scene to the ones of letters. */
function writeLetters({ scene }, ...numbers) {
	numbers.forEach(number => {
		scene.header.materials[number].text = {};
	});
}

test('the picture of letters comes when the picture needs it, and never too small to read', async () => {
	const { loader, state, asked } = create({ textures: [texture(1024), texture(1024)] });
	writeLetters(state, 1);

	loader.start();
	await pass(100);
	assert.deepEqual(asked, ['chunk 0', '0 in 64']);
	assert.deepEqual(loader.progress.textures, [1, 1]);
	assert.deepEqual(loader.progress.letters, [0, 0], 'nobody waits for letters that no picture needs');
	loader.update([0, 300]);
	assert.deepEqual(loader.progress.letters, [0, 1], 'the boards are still empty');
	await pass(500);

	assert.deepEqual(asked.slice(2), ['1 in 512']);
	assert.deepEqual(loader.progress.letters, [1, 1]);
});

test('a text that cannot come counts as a text, and so does every text without its picture', async () => {
	const { loader, state } = create({
		chunks: [[0], [1], [2], [3]], notShown: 1, textures: [texture(64), texture(64, { name: 'Font' }), texture(64), texture(64)],
		respond: (name, { Chunk }) => name === 'Textures.bin' ? answer(problem(31, 1, 'No data.')) : Chunk === '0' ? answer(problem(21, 0, 'Too long.')) : undefined,
	});
	writeLetters(state, 0, 1, 2, 3);
	state.scene.groups[2].parts.push({ submesh: 1, material: 1 });
	state.scene.groups[3].parts.push({ submesh: 1, material: 1 });

	loader.start();
	await pass(100);
	loader.update([0, 900, 0, 0]);
	await pass(500);

	assert.deepEqual(state.problems, [
		{ kind: 'text', text: 'Too long.', object: 0 }, { kind: 'texture', text: 'Font: No data.', object: 1 },
		{ kind: 'text', text: 'No letters.', object: 1 }, { kind: 'text', text: 'No letters.', object: 2 },
	], 'the last one is not shown by the game');
});
