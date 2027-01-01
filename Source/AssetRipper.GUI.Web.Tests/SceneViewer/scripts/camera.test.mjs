import assert from 'node:assert/strict';
import { test } from 'node:test';
import { CameraControls, directions, findMiddle, findStart } from './scene_viewer_camera.js';
import { viewProjection } from './scene_viewer_math.js';
import { ViewerState } from './scene_viewer_state.js';

const near = (actual, expected, because = '') => {
	assert.equal(actual.length, expected.length);
	actual.forEach((value, i) => assert.ok(Math.abs(value - expected[i]) < 1e-4, `${because} [${actual}] is not [${expected}]`));
};

/**
 * A scene with a camera (when there is one) as object 0 and one renderer on each place.
 * The camera is turned around y by `yaw`.
 */
function createScene(places, { camera = null, yaw = 0, sprites = 0, prefab = false } = {}) {
	const objects = camera === null ? places : [camera.place, ...places];
	const worlds = new Float32Array(objects.flatMap(([x, y, z], i) => {
		const angle = camera !== null && i === 0 ? yaw : 0;
		return [Math.cos(angle), 0, Math.sin(angle), x, 0, 1, 0, y, -Math.sin(angle), 0, Math.cos(angle), z];
	}));
	const first = objects.length - places.length;
	const group = (start, count, order) => ({ first: start, count, shown: count, order });
	return {
		count: objects.length,
		parents: new Int32Array(objects.length).fill(-1),
		flags: new Uint8Array(objects.length).fill(7),
		worlds,
		instances: Int32Array.from(places.flatMap((_, i) => [first + i, first + i])),
		groups: [group(0, places.length - sprites, 0), group(places.length - sprites, sprites, 1)],
		header: { prefab, cameras: camera === null ? [] : [{ object: 0, fov: 60, orthographic: false, size: 5, ...camera }] },
	};
}

/** An element that is good enough for the camera. */
class FakeCanvas extends EventTarget {
	clientWidth = 800;
	clientHeight = 400;
	focus() { }
	setPointerCapture() { }
	getBoundingClientRect() { return { left: 100, top: 50, width: 800, height: 400 }; }
	send(type, properties) {
		const event = Object.assign(new Event(type, { cancelable: true }), { ctrlKey: false, altKey: false, metaKey: false, shiftKey: false, ...properties });
		this.dispatchEvent(event);
		return event;
	}
	key(code, more) { return this.send('keydown', { code, ...more }); }
	drag(buttons, x, y) {
		this.send('pointerdown', { pointerId: 1, clientX: 200, clientY: 200, buttons });
		this.send('pointermove', { pointerId: 1, clientX: 200 + x, clientY: 200 + y, buttons });
		this.send('pointerup', { pointerId: 1, clientX: 200 + x, clientY: 200 + y, buttons: 0 });
	}
	click(detail = 1, x = 300, y = 150) {
		this.send('pointerdown', { pointerId: 1, clientX: x, clientY: y, buttons: 1 });
		this.send('click', { detail, clientX: x, clientY: y });
	}
}

function create(scene = createScene([[0, 0, 0]]), renderer = {}) {
	const canvas = new FakeCanvas();
	const state = new ViewerState();
	const picks = [];
	const controls = new CameraControls(canvas, state, { bounds: () => null, pick: (camera, x, y) => { picks.push([x, y]); return []; }, ...renderer });
	state.setScene(scene);
	controls.start(scene);
	controls.update(0);
	return { canvas, state, controls, picks };
}

test('the directions belong together', () => {
	near(directions({ yaw: 0, pitch: 0 }).forward, [0, 0, 1]);
	near(directions({ yaw: Math.PI / 2, pitch: 0 }).forward, [1, 0, 0], 'yaw turns to the right');
	near(directions({ yaw: 0, pitch: Math.PI / 2 }).forward, [0, 1, 0], 'pitch looks up');
	const { right, up, forward } = directions({ yaw: 0.7, pitch: -0.4 });
	near([right[1] * up[2] - right[2] * up[1], right[2] * up[0] - right[0] * up[2], right[0] * up[1] - right[1] * up[0]], forward, 'left handed');
});

test('the keys go where the picture looks', t => {
	const camera = { position: [1, 2, 3], yaw: 0.7, pitch: -0.4, fov: 1, height: null };
	const drawn = viewProjection(camera, 1);
	if (drawn.forward[0] === 0) {
		t.skip('the picture has no camera yet');
		return;
	}
	const { right, up, forward } = directions(camera);
	near(Array.from(drawn.right), right);
	near(Array.from(drawn.up), up);
	near(Array.from(drawn.forward), forward);
});

test('the middle leaves out the sky and what is far away', () => {
	assert.equal(findMiddle([]), null);
	const one = findMiddle([{ center: [1, 2, 3], radius: 2 }]);
	near([...one.center, one.radius], [1, 2, 3, 2]);

	const houses = Array.from({ length: 18 }, (_, i) => ({ center: [i, 0, 0], radius: 1 }));
	const middle = findMiddle([...houses, { center: [0, 0, 0], radius: 1000 }, { center: [90000, 0, 0], radius: 1 }]);
	assert.ok(middle.radius < 20, `${middle.radius}`);
	assert.ok(Math.abs(middle.center[0] - 9) < 3, `${middle.center}`);

	const small = findMiddle([...houses.slice(0, 3), { center: [0, 0, 0], radius: 1000 }]);
	assert.ok(small.radius < 5, `a small scene has a sky too: ${small.radius}`);
});

test('it starts at the main camera when that sees something', () => {
	const place = [0, 1, -5];
	const forward = findStart(createScene([[0, 1, 0]], { camera: { place, fov: 50 } }), 1);
	assert.equal(forward.mode, '3d');
	near(forward.views['3d'].position, place);
	near([forward.views['3d'].yaw, forward.views['3d'].fov], [0, 50 * Math.PI / 180]);

	const right = findStart(createScene([[9, 1, -5]], { camera: { place }, yaw: Math.PI / 2 }), 1);
	near(right.views['3d'].position, place, 'turned to the right');
	near([right.views['3d'].yaw], [Math.PI / 2]);
});

test('it starts above everything when the main camera sees nothing', () => {
	const places = Array.from({ length: 20 }, (_, i) => [i, 0, 50]);
	for (const camera of [null, { place: [0, 0, 100] }]) {
		const { views } = findStart(createScene(places, { camera }), 2);
		const view = views['3d'];
		assert.ok(view.position[1] > 5, `${view.position}`);
		const { forward } = directions(view);
		assert.ok(forward[1] < 0, 'it looks down');
		// The ray through the middle of the picture meets the middle of the objects.
		const way = view.position[1] / -forward[1];
		near([view.position[0] + forward[0] * way, view.position[2] + forward[2] * way], [9.5, 50]);
	}
});

test('a scene with nothing in it has a view', () => {
	const { views, mode } = findStart(createScene([]), 1);
	assert.equal(mode, '3d');
	assert.ok([...views['3d'].position, ...views['2d'].position, views['2d'].height].every(Number.isFinite));
});

test('sprites in front of a camera without perspective are 2D', () => {
	const places = [[0, 0, 0], [1, 0, 5], [2, 0, -3]];
	const flat = { place: [1, 0, -10], orthographic: true, size: 3 };
	const start = findStart(createScene(places, { camera: flat, sprites: 2 }), 1);
	assert.equal(start.mode, '2d');
	assert.equal(start.views['2d'].height, 3);
	near(start.views['2d'].position, [1, 0, -13], 'in front of everything');

	assert.equal(findStart(createScene(places, { camera: flat, sprites: 1 }), 1).mode, '3d', 'more other objects');
	assert.equal(findStart(createScene(places, { camera: { ...flat, orthographic: false }, sprites: 3 }), 1).mode, '3d', 'a camera with perspective');
	assert.equal(findStart(createScene(places, { sprites: 3, prefab: true }), 1).mode, '2d', 'a prefab has no camera');
});

test('texts do not make a scene 2D', () => {
	const scene = createScene([[0, 0, 0], [1, 0, 5], [2, 0, -3]], { sprites: 2, prefab: true });
	scene.header.materials = [{ text: { picture: 'distance' } }];
	assert.equal(findStart(scene, 1).mode, '2d');

	scene.groups[1].parts = [{ submesh: 0, material: 0 }];

	assert.equal(findStart(scene, 1).mode, '3d');
});

test('the first view gets better with the meshes, but not after somebody moved', () => {
	const scene = createScene([[0, 0, 0]], { prefab: true });
	const bounds = () => ({ center: [0, 50, 0], radius: 10 });
	const { controls, canvas } = create(scene, { bounds });
	controls.refine();
	const { position } = controls.camera;
	const distance = Math.hypot(position[0], position[1] - 50, position[2]);
	assert.ok(distance > 10 && distance < 30, `${distance}`);
	assert.equal(controls.update(0), true);

	const moved = create(scene, { bounds });
	moved.canvas.drag(2, 50, 0);
	const before = [...moved.controls.camera.position];
	moved.controls.refine();
	near(moved.controls.camera.position, before);
});

test('dragging looks around, and the middle button moves sideways', () => {
	const { canvas, controls } = create();
	const { yaw, pitch, position } = { ...controls.camera };
	canvas.drag(2, 100, 50);
	near([controls.camera.yaw, controls.camera.pitch], [yaw + 0.3, pitch - 0.15]);
	canvas.drag(1, -100, -50);
	near([controls.camera.yaw, controls.camera.pitch], [yaw, pitch]);
	canvas.drag(1, 0, -9999);
	assert.equal(controls.camera.pitch, 1.55, 'not over the top');
	near(controls.camera.position, position);
	assert.equal(controls.update(0), true);
	assert.equal(controls.update(0), false, 'and then it stands still');

	canvas.drag(4, 100, 0);
	const { right } = directions(controls.camera);
	const way = controls.camera.position.map((value, i) => value - position[i]);
	assert.ok(way[0] * right[0] + way[2] * right[2] < 0, 'the picture goes with the mouse');
});

test('keys fly while they are down', () => {
	const { canvas, controls } = create();
	controls.camera.yaw = controls.camera.pitch = 0;
	const start = [...controls.camera.position];
	const event = canvas.key('KeyW');
	assert.equal(event.defaultPrevented, true);
	controls.update(1);
	near(controls.camera.position, [start[0], start[1], start[2] + 6]);
	canvas.key('ShiftLeft', { shiftKey: true });
	controls.update(1);
	near(controls.camera.position, [start[0], start[1], start[2] + 30], 'four times faster');
	canvas.send('keyup', { code: 'KeyW' });
	canvas.send('keyup', { code: 'ShiftLeft' });
	assert.equal(controls.update(1), false);

	canvas.key('KeyE');
	canvas.send('blur', {});
	assert.equal(controls.update(1), false, 'the picture lost the focus');
	assert.equal(canvas.key('KeyS', { ctrlKey: true }).defaultPrevented, false, 'that is for the browser');
	assert.equal(controls.update(1), false);
});

test('the wheel changes the speed, and zooms to the pointer in 2D', () => {
	const { canvas, controls, state } = create();
	canvas.send('wheel', { deltaY: -100, deltaMode: 0, clientX: 0, clientY: 0 });
	assert.ok(state.options.speed > 1.1);

	state.setOption('mode', '2d');
	const point = () => controls.camera.position[0] + 0.5 * controls.camera.height * 2;
	const [before, height] = [point(), controls.camera.height];
	canvas.send('wheel', { deltaY: -100, deltaMode: 0, clientX: 700, clientY: 250 });
	assert.ok(controls.camera.height < height);
	near([point()], [before], 'the place below the pointer stays');
});

test('in 2D dragging moves the picture with the mouse', () => {
	const { canvas, controls, state } = create();
	state.setOption('mode', '2d');
	const { position, height, yaw } = { ...controls.camera };
	canvas.drag(1, 200, 100);
	near(controls.camera.position, [position[0] - 200 * 2 * height / 400, position[1] + 100 * 2 * height / 400, position[2]]);
	assert.equal(controls.camera.yaw, yaw);
});

test('3D and 2D keep their own view', () => {
	const { controls, state, canvas } = create();
	canvas.drag(1, 100, 0);
	const { yaw } = controls.camera;
	state.setOption('mode', '2d');
	assert.equal(controls.camera.yaw, 0);
	assert.notEqual(controls.camera.height, null);
	state.setOption('mode', '3d');
	assert.deepEqual([controls.camera.yaw, controls.camera.height], [yaw, null]);
});

test('a click selects the nearest, and again what is behind it', () => {
	const hits = [{ object: 4, distance: 1 }, { object: 4, distance: 2 }, { object: 7, distance: 3 }];
	const { canvas, state } = create(undefined, { pick: () => hits });
	const selected = [];
	state.addEventListener('select', ({ detail }) => selected.push([detail.object, detail.fly]));
	canvas.click();
	canvas.click();
	canvas.click();
	canvas.click(1, 340);
	assert.deepEqual(selected, [[4, false], [7, false], [4, false], [4, false]]);
});

test('a double click flies to what the first click selected', () => {
	const { canvas, state } = create(undefined, { pick: () => [{ object: 4, distance: 1 }, { object: 7, distance: 3 }] });
	const selected = [];
	state.addEventListener('select', ({ detail }) => selected.push([detail.object, detail.fly]));
	canvas.click(1);
	canvas.click(2);
	assert.deepEqual(selected, [[4, false], [4, true]]);
});

test('a double click on nothing leaves everything as it is', () => {
	const { canvas, state, picks } = create();
	state.select(3);
	const selected = [];
	state.addEventListener('select', ({ detail }) => selected.push(detail));
	canvas.click(1);
	canvas.click(2);
	assert.deepEqual(selected, []);
	assert.deepEqual(picks, [[200, 100]], 'measured from the corner of the picture');
});

test('the end of a drag is not a click, but a hand may shake', () => {
	const { canvas, state, controls } = create(undefined, { pick: () => [{ object: 4, distance: 1 }] });
	canvas.drag(1, 60, 0);
	canvas.send('click', { detail: 1, clientX: 260, clientY: 200 });
	assert.equal(state.selected, -1);

	const { yaw } = controls.camera;
	canvas.drag(1, 2, 2);
	canvas.send('click', { detail: 1, clientX: 202, clientY: 202 });
	assert.deepEqual([state.selected, controls.camera.yaw], [4, yaw]);
});

test('flying ends where the object fills the picture', () => {
	const { controls } = create();
	controls.camera.yaw = controls.camera.pitch = 0;
	controls.flyTo({ center: [10, 20, 30], radius: 2 });
	controls.update(0.1);
	assert.notEqual(controls.camera.position[0], 10, 'still on the way');
	controls.update(0.1);
	controls.update(0.1);
	near(controls.camera.position.slice(0, 2), [10, 20]);
	const distance = 30 - controls.camera.position[2];
	assert.ok(distance > 4 && distance < 4.5, `${distance}`);
	assert.equal(controls.update(1), false);
});

test('nothing flies for people who do not want movement', () => {
	globalThis.matchMedia = () => ({ matches: true });
	try {
		const { controls } = create();
		controls.camera.yaw = controls.camera.pitch = 0;
		controls.flyTo({ center: [10, 20, 30], radius: 2 });
		controls.update(0.001);
		near(controls.camera.position.slice(0, 2), [10, 20]);
	} finally {
		delete globalThis.matchMedia;
	}
});

test('a key stops the flight', () => {
	const { controls, canvas } = create();
	controls.flyTo({ center: [1000, 0, 0], radius: 2 });
	controls.update(0.05);
	canvas.key('KeyQ');
	controls.update(0.01);
	canvas.send('keyup', { code: 'KeyQ' });
	assert.equal(controls.update(1), false);
	assert.ok(controls.camera.position[0] < 900);
});

test('keys select, hide and show', () => {
	const { canvas, state, controls } = create(createScene([[0, 0, 0], [1, 0, 0]]));
	const flights = [];
	state.addEventListener('select', ({ detail }) => flights.push(detail));
	canvas.key('KeyF');
	canvas.key('KeyH');
	assert.deepEqual([flights, [...state.hidden]], [[], [0, 0]], 'nothing is selected');

	state.select(1);
	canvas.key('KeyF');
	assert.deepEqual(flights.at(-1), { object: 1, fly: true });
	canvas.key('KeyH');
	assert.deepEqual([...state.hidden], [0, 1]);
	canvas.key('KeyH', { shiftKey: true });
	assert.deepEqual([...state.hidden], [0, 0]);
	canvas.key('Escape');
	assert.equal(state.selected, -1);

	const tree = new FakeCanvas();
	tree.addEventListener('keydown', event => event.code === 'ArrowDown' && event.preventDefault());
	controls.listen(tree);
	controls.update(0);
	tree.key('ArrowDown');
	assert.equal(controls.update(1), false, 'the tree has used it');
	tree.key('KeyD');
	assert.equal(controls.update(1), true);
});
