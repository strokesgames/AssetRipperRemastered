import assert from 'node:assert/strict';
import { test } from 'node:test';
import { TreeModel } from './scene_viewer_tree.js';

/** Objects as [name, parent, ...classes]. */
function createScene(objects) {
	return {
		count: objects.length,
		parents: Int32Array.from(objects, object => object[1]),
		name: i => objects[i][0],
		classesOf: i => objects[i].slice(2),
	};
}

/** House (Door (Handle), Wall), Tree, Street (Lamp) */
const town = createScene([
	['House', -1, 'Transform'],
	['Door', 0, 'Transform', 'AutoDoor'],
	['Handle', 1, 'Transform', 'MeshRenderer'],
	['Wall', 0, 'Transform', 'MeshRenderer'],
	['Tree', -1, 'Transform'],
	['Street', -1, 'Transform'],
	['Door lamp', 5, 'Transform', 'Light', 'DoorLight'],
]);

const names = (scene, model) => Array.from(model.rows.subarray(0, model.count), i => scene.name(i));

test('only objects with open parents have a row', () => {
	const model = new TreeModel(town);
	assert.deepEqual(names(town, model), ['House', 'Tree', 'Street']);

	model.setOpen(0, true);
	assert.deepEqual(names(town, model), ['House', 'Door', 'Wall', 'Tree', 'Street']);
	model.setOpen(1, true);
	assert.deepEqual(names(town, model), ['House', 'Door', 'Handle', 'Wall', 'Tree', 'Street']);
	model.setOpen(0, false);
	assert.deepEqual(names(town, model), ['House', 'Tree', 'Street']);
	model.setOpen(0, true);
	assert.equal(model.rowOf(2), 2, 'what is open below stays open');
	assert.equal(model.rowOf(6), -1);
	model.setOpen(4, true);
	assert.equal(model.isOpen(4), false, 'there is nothing to open');
});

test('objects know their place', () => {
	const model = new TreeModel(town);
	assert.deepEqual([0, 1, 2, 6].map(i => model.depth(i)), [0, 1, 2, 1]);
	assert.deepEqual([model.place(3), model.place(5)], [{ position: 2, size: 2 }, { position: 3, size: 3 }]);
	assert.deepEqual([0, 2, 4].map(i => model.hasChildren(i)), [true, false, false]);
});

test('the only object at the top is open', () => {
	const scene = createScene([['Level', -1], ['House', 0], ['Door', 1]]);
	assert.deepEqual(names(scene, new TreeModel(scene)), ['Level', 'House']);
	const empty = createScene([]);
	assert.deepEqual(names(empty, new TreeModel(empty)), []);
});

test('children keep their order when other objects are between them', () => {
	const scene = createScene([['A', -1], ['B', -1], ['A1', 0], ['B1', 1], ['A2', 0]]);
	const model = new TreeModel(scene);
	model.setOpen(0, true);
	model.setOpen(1, true);
	assert.deepEqual(names(scene, model), ['A', 'A1', 'A2', 'B', 'B1']);
});

test('an object that is selected in the picture gets a row', () => {
	const model = new TreeModel(town);
	model.reveal(2);
	assert.equal(model.rowOf(2), 2);
	assert.equal(model.isOpen(2), false);
	assert.equal(model.isOpen(5), false);
});

test('the search finds names, classes and both', () => {
	const model = new TreeModel(town);
	const find = text => {
		model.search(text);
		return names(town, model);
	};
	assert.deepEqual(find('DOOR'), ['Door', 'Door lamp']);
	assert.deepEqual(find('t:door'), ['Door', 'Door lamp']);
	assert.deepEqual(find('t:Door lamp'), ['Door lamp']);
	assert.deepEqual(find('T:meshrenderer'), ['Handle', 'Wall']);
	assert.deepEqual(find(' t:light '), ['Door lamp']);
	assert.deepEqual(find('t:nothing'), []);
	assert.deepEqual(find('.*'), [], 'it is a text and not a pattern');
	assert.equal(model.isSearch, true);
	assert.deepEqual(find('t:'), ['House', 'Tree', 'Street'], 'nothing to look for yet');
	assert.equal(model.isSearch, false);
});

test('objects that are opened during a search are open after it', () => {
	const model = new TreeModel(town);
	model.search('lamp');
	model.reveal(2);
	assert.deepEqual(names(town, model), ['Door lamp']);
	model.search('');
	assert.equal(model.rowOf(2), 2);
});

test('deep trees do not end in a stack overflow', () => {
	const count = 100000;
	const scene = createScene(Array.from({ length: count }, (_, i) => [`${i}`, i - 1]));
	const model = new TreeModel(scene);
	model.reveal(count - 1);
	assert.deepEqual([model.count, model.depth(count - 1)], [count, 0xffff]);
});

test('100,000 objects change in under 50 ms', () => {
	const count = 100000;
	const classes = Array.from({ length: 200 }, (_, i) => `Class${i}`);
	const bytes = new TextEncoder().encode('Chair (12345)');
	const decoder = new TextDecoder();
	const cache = new Array(count);
	const scene = {
		count,
		parents: Int32Array.from({ length: count }, (_, i) => i % 100 === 0 ? -1 : i - i % 10 === i ? i - i % 100 : i - i % 10),
		name: i => cache[i] ??= `${decoder.decode(bytes)} ${i}`,
		classesOf: i => ['Transform', classes[i % 200], 'MeshRenderer'],
	};
	// The computer can be busy with something else, so the fastest of some tries counts.
	const measure = change => Math.min(...Array.from({ length: 5 }, () => {
		const before = performance.now();
		change();
		return performance.now() - before;
	}));

	const times = { create: measure(() => new TreeModel(scene)) };
	// All of them have a row, and one has something below it.
	const flat = new TreeModel({ ...scene, parents: Int32Array.from({ length: count }, (_, i) => i === 5 ? 4 : -1) });
	times.open = measure(() => flat.setOpen(4, !flat.isOpen(4)));
	assert.ok(flat.count >= count - 1);

	const model = new TreeModel(scene);
	const slices = [];
	for (let isReady = false; !isReady;) {
		const before = performance.now();
		isReady = model.prepare(before + 6);
		slices.push(performance.now() - before);
	}
	times.slice = slices.sort((a, b) => a - b)[Math.floor(slices.length / 2)];
	times.name = measure(() => model.search('chair'));
	assert.equal(model.count, count);
	times.type = measure(() => model.search('t:class1 (12345) 77'));
	times.select = measure(() => model.rowOf(count - 1));
	times.end = measure(() => model.search(''));

	for (const [what, time] of Object.entries(times)) {
		assert.ok(time < 50, `${what}: ${time} ms`);
	}
});
