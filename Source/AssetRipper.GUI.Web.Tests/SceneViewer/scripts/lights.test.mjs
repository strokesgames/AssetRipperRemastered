import assert from 'node:assert/strict';
import { test } from 'node:test';
import { chooseLamps, lampsInCells, lampsPerInstance, noLamp, packLamps, readLights, weaken } from './scene_viewer_lights.js';

const identity = [1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0];
const cube = [-0.5, -0.5, -0.5, 0.5, 0.5, 0.5];

const at = (x, y, z) => [1, 0, 0, x, 0, 1, 0, y, 0, 0, 1, z];
/** Its z axis points down. */
const lookingDown = (x, y, z) => [1, 0, 0, x, 0, 0, -1, y, 0, 1, 0, z];

/** A scene with a light on every object, and one object more without a light and without a turn. */
function read(lights, places, header = {}) {
	return readLights({
		header: {
			linear: true, pipeline: 'urp', ...header,
			lights: lights.map((light, object) => ({ object, type: 'point', color: [1, 1, 1], intensity: 1, range: 10, angles: [0, 0], baked: false, ...light })),
		},
		worlds: Float32Array.from([...places.flat(), ...identity]),
	});
}

const choose = (lights, box = cube, withBaked = true, cells = []) => chooseLamps(lights, box, Float32Array.from(identity), 0, withBaked, cells);

test('the strongest of three lamps comes first, and one that is too far away does not come', () => {
	const lights = read([{ range: 100 }, { intensity: 50, range: 100 }, { intensity: 1000, range: 5 }], [at(3, 0, 0), at(6, 0, 0), at(0, 6, 0)]);

	assert.deepEqual(choose(lights), [1, 0]);
});

test('a small object with too many lamps gets the eight strongest, and always the same ones', () => {
	const lights = read(Array.from({ length: 20 }, (_, i) => ({ intensity: 1 + i % 7 })), Array.from({ length: 20 }, () => at(0, 3, 0)));
	const cells = [];

	const chosen = choose(lights, cube, true, cells);

	assert.deepEqual(chosen, [lampsInCells, 1, 1, 1, 0, 0]);
	assert.deepEqual(cells, [6, 13, 5, 12, 19, 4, 11, 18]);
	assert.deepEqual(choose(lights, cube, true, cells), [lampsInCells, 1, 1, 1, 1, 0]);
	assert.deepEqual(cells.slice(8), cells.slice(0, 8));
});

test('a floor with many lamps gets all of them, each one where it is', () => {
	const places = Array.from({ length: 60 }, (_, i) => [10 * (i % 10), 3, 10 * Math.floor(i / 10)]);
	const lights = read(places.map(() => ({ range: 11 })), places.map(place => at(...place)));
	const [box, stretched] = [[0, 0, 0, 1, 0, 1], Float32Array.of(90, 0, 0, 0, 0, 1, 0, 0, 0, 0, 50, 0)];
	const cells = Array(8 * 70000).fill(noLamp);

	const [mark, countX, countY, countZ, low, high] = chooseLamps(lights, box, stretched, 0, true, cells);

	assert.equal(mark, lampsInCells);
	assert.equal(countY, 1);
	assert.equal(low + 65536 * high, 70000);
	assert.equal(cells.length, 8 * (70000 + countX * countZ));
	assert.ok(countX * countZ <= 1024 && countX > countZ);
	let most = 0;
	for (let x = 0.5; x < 90; x += 3.1) {
		for (let z = 0.5; z < 50; z += 2.3) {
			const start = 8 * (70000 + Math.floor(x / 90 * countX) + countX * Math.floor(z / 50 * countZ));
			const own = cells.slice(start, start + 8);
			const reached = places.flatMap((place, i) => Math.hypot(place[0] - x, place[1], place[2] - z) < 11 ? [i] : []);
			most = Math.max(most, reached.length);
			assert.ok(reached.every(i => own.includes(i)), `${reached} at ${x}, ${z}, but there are ${own}`);
		}
	}
	assert.ok(most >= 4);
});

test('a lamp at the end of a long wall is as strong as one in the middle', () => {
	const lights = read([{ intensity: 1 }, { intensity: 1.1 }], [at(0, 0, 1), at(50, 0, 1)]);

	assert.deepEqual(choose(lights, [-50, -0.5, -0.5, 50, 0.5, 0.5]), [1, 0]);
	assert.deepEqual(choose(lights), [0]);
});

test('a spot light only counts where its cone goes', () => {
	const lights = read([{ type: 'spot', angles: [60, 30] }, { type: 'spot', angles: [60, 30] }], [lookingDown(0, 4, 0), at(0, 4, 0)]);

	assert.deepEqual(lights.lamps[0].direction.map(Math.round), [0, -1, 0]);
	assert.deepEqual(choose(lights), [0]);
});

test('an object with a light map does not get baked lamps', () => {
	const lights = read([{ baked: true }, {}], [at(0, 2, 0), at(0, 3, 0)]);

	assert.deepEqual(choose(lights), [0, 1]);
	assert.deepEqual(choose(lights, cube, false), [1]);
});

test('an object that is flat in one direction still gets its lamps', () => {
	const lights = read([{}], [at(0, 2, 0)]);

	assert.deepEqual(chooseLamps(lights, cube, Float32Array.of(1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1, 0), 0, true, []), [0]);
});

test('the two strongest suns are kept, and black lights and ones without a range are not', () => {
	const directional = { type: 'directional', range: 0 };
	const { suns, lamps } = read([{ ...directional, intensity: 0.2 }, { ...directional, intensity: 2 }, { ...directional, baked: true }, { color: [0, 0, 0] }, { range: 0 }], Array.from({ length: 5 }, () => lookingDown(0, 0, 0)));

	assert.deepEqual(suns.map(({ strength, baked }) => [strength, baked]), [[2, false], [1, true]]);
	assert.deepEqual(suns[0].direction.map(value => value + 0), [0, -1, 0]);
	assert.deepEqual(lamps, []);
});

test('colors become light like the pipeline does it', () => {
	const color = (header, light) => read([{ color: [0.5, 1, 0], intensity: 2, ...light }], [at(0, 0, 0)], header).lamps[0].color.map(value => +value.toFixed(4));

	assert.deepEqual(color({ pipeline: 'urp' }), [0.4353, 2, 0]);
	assert.deepEqual(color({ pipeline: 'builtin' }), [1, 4.5948, 0]);
	assert.deepEqual(color({ pipeline: 'builtin', linear: false }), [1, 2, 0]);
});

test('light gets weaker with the distance and ends at the range', () => {
	assert.equal(weaken(2, 1e6, true), 0.25);
	assert.equal(weaken(0, 10, true), 100);
	assert.equal(weaken(10, 10, true), 0);
	assert.equal(weaken(11, 10, false), 0);
	assert.equal(weaken(0, 10, false), 1);
	assert.ok(Math.abs(weaken(5, 10, false) - 1 / 7.25) < 1e-9);
	assert.ok(weaken(9.99, 10, false) < 0.001);
});

test('the numbers of a spot light make 1 inside and 0 at the edge', () => {
	const { lamps } = read([{ type: 'spot', angles: [90, 60] }], [lookingDown(1, 2, 3)]);
	const numbers = packLamps(lamps);

	assert.deepEqual([...numbers.subarray(0, 4)], [1, 2, 3, 10]);
	assert.equal(numbers[7], 1);
	assert.equal(numbers.length, 16 * 256);
	assert.equal(packLamps(Array(257).fill(lamps[0]))[16 * 256], 1);
	const strength = degrees => numbers[11] * Math.cos(degrees * Math.PI / 180) + numbers[12];
	assert.ok(Math.abs(strength(45)) < 1e-5 && Math.abs(strength(30) - 1) < 1e-5);
});
