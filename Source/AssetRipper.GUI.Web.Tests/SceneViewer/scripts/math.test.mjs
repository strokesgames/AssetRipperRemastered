import assert from 'node:assert/strict';
import { test } from 'node:test';
import { closestPoint, inverse, largestScale, movePoint, rayThrough, viewProjection } from './scene_viewer_math.js';

const cameras = [
	{ position: [0, 0, 0], yaw: 0, pitch: 0, fov: Math.PI / 3, height: null },
	{ position: [120, -7, 3.5], yaw: 2.2, pitch: -0.9, fov: 0.7, height: null },
	{ position: [-4, 2, 9], yaw: -0.4, pitch: 1.2, fov: 1, height: 5 },
];

/** Where the graphics card puts a point of the world: x and y from -1 to 1 and the depth. */
function project({ matrix }, [x, y, z]) {
	const [a, b, c, w] = [0, 1, 2, 3].map(i => matrix[i] * x + matrix[4 + i] * y + matrix[8 + i] * z + matrix[12 + i]);
	return [a / w, b / w, c / w, w];
}

function near(actual, expected, tolerance = 1e-4) {
	assert.equal(actual.length, expected.length);
	actual.forEach((value, i) => assert.ok(Math.abs(value - expected[i]) <= tolerance, `${actual} is not ${expected}`));
}

test('a camera without a turn looks along z, x is right and y is up', () => {
	const view = viewProjection(cameras[0], 2);

	near(view.right, [1, 0, 0]);
	near(view.up, [0, 1, 0]);
	near(view.forward, [0, 0, 1]);
	const [x, y] = project(view, [1, 2, 10]);
	assert.ok(x > 0 && y > 0);
	near(project(view, [0, Math.tan(Math.PI / 6) * 10, 10]).slice(0, 2), [0, 1]);
	near(project(view, [Math.tan(Math.PI / 6) * 20, 0, 10]).slice(0, 2), [1, 0]);
});

test('yaw turns to the right and pitch looks up', () => {
	near(viewProjection({ ...cameras[0], yaw: Math.PI / 2 }, 1).forward, [1, 0, 0]);
	near(viewProjection({ ...cameras[0], pitch: Math.PI / 4 }, 1).forward, [0, Math.SQRT1_2, Math.SQRT1_2]);
	near(viewProjection({ ...cameras[0], pitch: Math.PI / 4 }, 1).up, [0, Math.SQRT1_2, -Math.SQRT1_2]);
});

test('a line through a pixel is the way back', () => {
	for (const camera of cameras) {
		const view = viewProjection(camera, 800 / 500);
		for (const [x, y] of [[400, 250], [0, 0], [799, 3], [130.5, 460]]) {
			const { origin, direction, start } = rayThrough(camera, x, y, 800, 500);
			near([Math.hypot(...direction)], [1]);
			for (const distance of [0.5, 40, 3000]) {
				const point = origin.map((value, i) => value + direction[i] * distance);
				near(project(view, point).slice(0, 2), [x / 400 - 1, 1 - y / 250], 2e-3);
			}
			near([project(view, origin.map((value, i) => value + direction[i] * start))[2]], [-1], 1e-2);
		}
	}
});

test('what is behind the camera is not in the picture, and nothing is too far away', () => {
	const view = viewProjection(cameras[0], 1);

	assert.ok(project(view, [0, 0, -5])[3] < 0);
	assert.ok(project(view, [0, 0, 0.049])[2] < -1);
	assert.ok(Math.abs(project(view, [0, 0, 0.051])[2]) < 1);
	assert.ok(project(view, [0, 0, 1e6])[2] <= 1);
	assert.ok(Math.abs(project(viewProjection(cameras[0], 1, 30), [0, 0, 30])[2] + 1) < 1e-5);
	assert.ok(Math.abs(project(viewProjection(cameras[2], 1), [-4, 2, 0])[2]) < 1);
});

test('the inverse of a matrix leads back, also when it mirrors', () => {
	const worlds = Float32Array.of(9, 9, 0, 0, -2, 5, 3, 0, 0, 6, 0, 0.5, 0, 7);
	const inverted = inverse(worlds, 2);

	near(movePoint(worlds, 2, 1, 2, 3), [-1, 9, 8]);
	near(movePoint(inverted, 0, -1, 9, 8), [1, 2, 3]);
	near(movePoint(worlds, -12, 1, 2, 3), [1, 2, 3]);
	assert.equal(inverse(Float32Array.of(1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1, 0), 0), null);
	assert.equal(largestScale(worlds, 2), 3);
	assert.equal(largestScale(worlds, -12), 1);
});

test('the closest point is on the side of the box, or the point itself', () => {
	const box = [-1, -1, -1, 1, 1, 1];
	const worlds = Float32Array.of(2, 0, 0, 10, 0, 1, 0, 0, 0, 0, 1, 0);

	near(closestPoint(box, worlds, 0, inverse(worlds, 0), [0, 0.5, 0]), [8, 0.5, 0]);
	near(closestPoint(box, worlds, 0, inverse(worlds, 0), [11, 0.5, 0]), [11, 0.5, 0]);
	near(closestPoint(box, worlds, 0, null, [0, 0, 0]), [10, 0, 0]);
	near(closestPoint(box, worlds, -12, inverse(worlds, -12), [5, 5, 0]), [1, 1, 0]);
});
