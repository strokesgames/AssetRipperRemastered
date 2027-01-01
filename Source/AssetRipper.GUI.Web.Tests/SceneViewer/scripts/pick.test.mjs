import assert from 'node:assert/strict';
import { test } from 'node:test';
import { createBoxes, hitInstance, meetsBox, sortHits } from './scene_viewer_pick.js';

const identity = Float32Array.of(1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0);

/** Looks at someone who stands in front of it (z below 0) and looks forward. Clockwise from there, like Unity's quad. */
const quad = {
	positions: Float32Array.of(-1, -1, 0, 1, -1, 0, -1, 1, 0, 1, 1, 0),
	indices: Uint16Array.of(0, 3, 1, 3, 0, 2),
	ranges: Int32Array.of(0, 6),
};

const forward = (x, y, z, start = 0) => ({ origin: [x, y, z], direction: [0, 0, 1], start });
const hit = (mesh, worlds, at, ray, cull, all) => hitInstance(mesh, createBoxes(mesh), worlds, at, 0, ray, cull, all);
const distances = hits => hits.map(({ distance }) => +distance.toFixed(4));

test('only the side that is drawn is hit', () => {
	const front = forward(0.2, 0.3, -5);
	const back = { origin: [0.2, 0.3, 5], direction: [0, 0, -1], start: 0 };

	assert.deepEqual([0, 1, 2].map(cull => hit(quad, identity, 0, front, cull).length), [1, 0, 1]);
	assert.deepEqual([0, 1, 2].map(cull => hit(quad, identity, 0, back, cull).length), [1, 1, 0]);
	assert.deepEqual(distances(hit(quad, identity, 0, front, 2)), [5]);
	assert.deepEqual(hit(quad, identity, 0, forward(1.2, 0, -5), 0), []);
});

test('a mirrored object has the same front', () => {
	const mirrored = Float32Array.of(-2, 0, 0, 10, 0, 1, 0, 0, 0, 0, 1, 7);

	assert.deepEqual(distances(hit(quad, mirrored, 0, forward(11.5, 0, 0), 2)), [7]);
	assert.deepEqual(hit(quad, mirrored, 0, forward(11.5, 0, 0), 1), []);
	assert.deepEqual(hit(quad, mirrored, 0, forward(12.5, 0, 0), 0), []);
});

test('vertices that are in the world already need no matrix', () => {
	const moved = Float32Array.of(1, 0, 0, 100, 0, 1, 0, 0, 0, 0, 1, 0);

	assert.deepEqual(distances(hit(quad, moved, -12, forward(0, 0, -3), 2)), [3]);
	assert.deepEqual(hit(quad, moved, 0, forward(0, 0, -3), 2), []);
});

test('an object without depth can be hit, and the distance is the one in the world', () => {
	const cube = {
		positions: Float32Array.from([-1, 1].flatMap(z => [-1, -1, z, 1, -1, z, -1, 1, z, 1, 1, z])),
		indices: Uint16Array.of(0, 3, 1, 3, 0, 2, 4, 5, 7, 7, 6, 4),
		ranges: Int32Array.of(0, 12),
	};
	const flat = Float32Array.of(3, 0, 0, 0, 0, 3, 0, 0, 0, 0, 0, 4);

	assert.deepEqual(distances(hit(cube, flat, 0, forward(2.5, 2.5, 0), 2)), [4]);
	assert.deepEqual(distances(hit(cube, identity, 0, forward(0.5, 0.25, -3), 0, true)), [2, 4]);
	assert.deepEqual(distances(hit(cube, identity, 0, forward(0.5, 0.25, -3, 3), 0, true)), [4]);
});

test('what is before the start of the picture is not hit', () => {
	assert.deepEqual(hit(quad, identity, 0, forward(0, 0, -5, 6), 0), []);
	assert.deepEqual(distances(hit(quad, identity, 0, forward(0, 0, 5, -100), 0)), [-5]);
});

test('the weights lead to the place in the triangle', () => {
	const [{ corners, weights }] = hit(quad, identity, 0, forward(0.5, -0.25, -5), 2);

	const place = [0, 1].map(k => corners.reduce((sum, corner, i) => sum + weights[i] * quad.positions[3 * corner + k], 0));

	assert.deepEqual(place, [0.5, -0.25]);
});

test('with many triangles the same one is found as by looking at all of them', () => {
	const positions = [];
	let seed = 1;
	const random = () => (seed = seed * 16807 % 2147483647) / 2147483647;
	for (let i = 0; i < 1000; i++) {
		const middle = [random() * 10, random() * 10, random() * 10];
		for (let k = 0; k < 9; k++) {
			positions.push(middle[k % 3] + random());
		}
	}
	const mesh = { positions: Float32Array.from(positions), indices: Uint32Array.from({ length: 3000 }, (_, i) => i), ranges: Int32Array.of(300, 2700) };
	const oneBox = [Float32Array.from({ length: 300 }, (_, i) => i % 6 < 3 ? -Infinity : Infinity)];
	const boxes = createBoxes(mesh);
	let found = 0;

	for (let i = 0; i < 200; i++) {
		const ray = { origin: [random() * 10, random() * 10, -5], direction: [0, 0, 1], start: 0 };
		const hits = hitInstance(mesh, boxes, identity, 0, 0, ray, 0);
		assert.deepEqual(hits, hitInstance(mesh, oneBox, identity, 0, 0, ray, 0));
		assert.ok(hits.every(({ corners }) => Math.min(...corners) >= 300));
		found += hits.length;
	}
	assert.ok(found > 50);
	assert.equal(boxes[0].length, 6 * Math.ceil(900 / 64));
});

test('a line inside of the side of a box meets it', () => {
	const box = [0, 0, 0, 1, 0, 1];

	assert.equal(meetsBox(forward(0, 0, -1), box, 0, 0, Infinity), true);
	assert.equal(meetsBox(forward(0, 0.1, -1), box, 0, 0, Infinity), false);
	assert.equal(meetsBox(forward(0.5, 0, -1), box, 0, 0, 0.5), false);
});

test('what was drawn last is on top, but not of something solid in front of it', () => {
	const hits = [
		{ name: 'far sprite on top', distance: 9, solid: false, order: 8 },
		{ name: 'near sprite', distance: 5, solid: false, order: 7 },
		{ name: 'wall', distance: 6, solid: true, order: 1 },
		{ name: 'glass', distance: 3, solid: false, order: 2 },
		{ name: 'sprite behind the wall', distance: 8, solid: false, order: 3 },
	];

	assert.deepEqual(sortHits(hits).map(({ name }) => name), ['near sprite', 'glass', 'wall', 'far sprite on top', 'sprite behind the wall']);
});
