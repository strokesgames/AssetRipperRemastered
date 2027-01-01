import assert from 'node:assert/strict';
import { test } from 'node:test';
import { FormatError, parseGeometry, parseScene, parseTextures } from './scene_viewer_format.js';

/** Writes numbers with their size: ['i', 1, 2] int32, 'I' uint32, 'f' float32, 'H' uint16, 'B' uint8, 'b' int8, 's' UTF-8. Nothing is filled up. */
function bytes(...parts) {
	const types = { i: ['setInt32', 4], I: ['setUint32', 4], f: ['setFloat32', 4], H: ['setUint16', 2], B: ['setUint8', 1], b: ['setInt8', 1] };
	const result = [];
	for (const [type, ...values] of parts) {
		if (type === 's') {
			result.push(...new TextEncoder().encode(values[0]));
			continue;
		}
		const [set, size] = types[type];
		for (const value of values) {
			const view = new DataView(new ArrayBuffer(size));
			view[set](0, value, true);
			result.push(...new Uint8Array(view.buffer));
		}
	}
	return result;
}

function answer(...sections) {
	const result = bytes(['i', 0x56535241, 1]);
	for (const [kind, ...parts] of sections) {
		const payload = bytes(...parts);
		result.push(...bytes(['i', kind, payload.length]), ...payload);
		while (result.length % 8 !== 0) {
			result.push(0);
		}
	}
	return new Uint8Array(result).buffer;
}

const header = { token: 'abc', classes: ['Transform', 'Shop'], groups: [[5, 0, 2, 1, -1, 1, 3, 0, 7, 1, -1]] };
const identity = [1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0];

function sceneSections() {
	return new Map([
		[1, ['s', JSON.stringify(header)]],
		[2, ['i', -1, 0]],
		[3, ['B', 3, 7]],
		[4, ['I', 0, 6, 9]],
		[5, ['s', 'Größ€']],
		[6, ['f', ...identity, ...identity]],
		[7, ['i', 1, 1, 0, -1]],
		[8, ['f', 1, 1, 0, 0, 0.5, 0.5, 0.25, 0]],
		[9, ['B', 255, 255, 255, 255, 1, 2, 3, 4]],
		[10, ['I', 0, 1, 3]],
		[11, ['H', 0, 0, 1]],
		[12, ['B', 0, 3]],
	]);
}

const sceneAnswer = sections => answer(...sections.entries().map(([kind, part]) => [kind, part]));

test('a scene is read', () => {
	const scene = parseScene(sceneAnswer(sceneSections()));

	assert.equal(scene.count, 2);
	assert.equal(scene.header.token, 'abc');
	assert.deepEqual([...scene.parents], [-1, 0]);
	assert.deepEqual([...scene.flags], [3, 7]);
	assert.deepEqual([scene.name(0), scene.name(1)], ['Größ', '€']);
	assert.deepEqual([scene.classesOf(0), scene.classesOf(1)], [['Transform'], ['Transform', 'Shop']]);
	assert.deepEqual([...scene.worlds.subarray(12)], identity);
	assert.deepEqual([...scene.instances], [1, 1, 0, -1]);
	assert.equal(scene.instanceLightmaps[6], 0.25);
	assert.equal(scene.instanceColors[7], 4);
	assert.deepEqual([...scene.instanceFlags], [0, 3]);
	assert.deepEqual(scene.groups, [{ mesh: 5, first: 0, count: 2, shown: 1, lightmap: -1, mirrored: true, order: 3, parts: [{ submesh: 0, material: 7 }, { submesh: 1, material: -1 }] }]);
});

test('unknown sections are skipped', () => {
	const sections = sceneSections();
	sections.set(99, ['B', 1, 2, 3]);

	assert.equal(parseScene(sceneAnswer(sections)).count, 2);
});

test('a scene without objects is fine', () => {
	const empty = { ...header, groups: [] };
	const sections = new Map([[1, ['s', JSON.stringify(empty)]], [4, ['I', 0]], [10, ['I', 0]], ...[2, 3, 5, 6, 7, 8, 9, 11, 12].map(kind => [kind, ['B']])]);

	assert.equal(parseScene(sceneAnswer(sections)).count, 0);
});

test('damaged scenes are not read', () => {
	const damage = [
		[2, ['i', -1, 1]], // its own parent
		[2, ['i', 1, -1]], // the parent comes later
		[3, ['B', 1]], // one flag is missing
		[4, ['I', 0, 6, 10]], // the last name ends behind the end
		[7, ['i', 1, 1]], // the group has two instances
		[11, ['H', 0]],
	];
	for (const [kind, part] of damage) {
		const sections = sceneSections();
			sections.set(kind, part);
		assert.throws(() => parseScene(sceneAnswer(sections)), FormatError, `section ${kind}`);
	}

	const missing = sceneSections();
	missing.delete(6);
	assert.throws(() => parseScene(sceneAnswer(missing)), FormatError);
});

test('meshes are read, with and without everything', () => {
	const buffer = answer(
		[20,
			['i', 4, 3, 3, 1, 1 | 2 | 8, 0], ['f', 0, 0, 0, 1, 1, 0], ['i', 0, 3], ['f', 1.5],
			['f', 0, 0, 0, 1, 0, 0, 0, 1, 0], ['b', 0, 0, -127, 0, 0, 0, -127, 0, 0, 0, -127, 0], ['f', 0, 0, 1, 0, 0, 1],
			['B', 255, 0, 0, 255, 0, 255, 0, 255, 0, 0, 255, 255], ['H', 0, 1, 2]],
		[21, ['i', 9], ['s', 'gr\u00f6\u00dfer']],
		[20, ['i', 5, 1, 3, 1, 4 | 16, 0], ['f', 0, 0, 0, 0, 0, 0], ['i', 0, 3], ['f', 0], ['f', 7, 8, 9], ['f', 0.5, 0.25], ['I', 0, 0, 0]]);

	const { meshes, problems } = parseGeometry(buffer);

	assert.deepEqual(problems, [{ id: 9, reason: 'größer' }]);
	const [first, second] = meshes;
	assert.deepEqual([first.id, first.vertices, first.uvDensity[0]], [4, 3, 1.5]);
	assert.deepEqual([...first.box], [0, 0, 0, 1, 1, 0]);
	assert.deepEqual([...first.ranges], [0, 3]);
	assert.deepEqual([...first.positions], [0, 0, 0, 1, 0, 0, 0, 1, 0]);
	assert.equal(first.normals[2], -127);
	assert.deepEqual([...first.uv0], [0, 0, 1, 0, 0, 1]);
	assert.equal(first.uv1, null);
	assert.equal(first.colors[8], 0);
	assert.ok(first.indices instanceof Uint16Array);
	assert.deepEqual([...first.indices], [0, 1, 2]);
	assert.deepEqual([second.normals, second.uv0, second.colors], [null, null, null]);
	assert.deepEqual([...second.positions], [7, 8, 9]);
	assert.deepEqual([...second.uv1], [0.5, 0.25]);
	assert.ok(second.indices instanceof Uint32Array);
});

test('textures are read', () => {
	const buffer = answer(
		[30, ['i', 3, 1, 4, 4, 1, 8, 1, 0], ['B', 1, 2, 3, 4, 5, 6, 7, 8]],
		[31, ['i', 6], ['s', 'no data']],
		[30, ['i', 2, 7, 1, 1, 1, 4, 0, 0], ['B', 9, 9, 9, 9]]);

	const { textures, problems } = parseTextures(buffer);

	assert.deepEqual(problems, [{ id: 6, reason: 'no data' }]);
	assert.deepEqual(textures.map(texture => ({ ...texture, data: [...texture.data] })), [
		{ id: 3, code: 1, width: 4, height: 4, levels: 1, best: true, data: [1, 2, 3, 4, 5, 6, 7, 8] },
		{ id: 2, code: 7, width: 1, height: 1, levels: 1, best: false, data: [9, 9, 9, 9] },
	]);
});

test('an answer that is cut off is not read', () => {
	const whole = answer([30, ['i', 3, 7, 1, 1, 1, 4, 1, 0], ['B', 1, 2, 3, 4]]);
	assert.equal(parseTextures(whole).textures.length, 1);
	for (const length of [0, 4, 12, 20, whole.byteLength - 8]) {
		assert.throws(() => parseTextures(whole.slice(0, length)), FormatError, `${length} bytes`);
	}
	const wrongCount = answer([30, ['i', 3, 7, 1, 1, 1, 4000, 1, 0], ['B', 1, 2, 3, 4]]);
	assert.throws(() => parseTextures(wrongCount), FormatError);
});

test('another version asks for a reload', () => {
	const next = new Uint8Array(bytes(['i', 0x56535241, 2])).buffer;
	assert.throws(() => parseTextures(next), error => error instanceof FormatError && error.kind === 'version');
	const page = new TextEncoder().encode('<!DOCTYPE html>').buffer;
	assert.throws(() => parseTextures(page), error => error instanceof FormatError && error.kind === 'damaged');
});
