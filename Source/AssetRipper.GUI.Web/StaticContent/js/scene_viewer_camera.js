// Moves the camera with mouse and keys, and finds the first view of a scene.
//
// Angles are in radians. Yaw 0 looks along z, a positive yaw turns to the right, a positive pitch looks up.

const radiansPerPixel = 0.003;
const radiansPerSecond = 1.5;
const steepestPitch = 1.55;
const flightSeconds = 0.25;
/** A pointer that moved less than this was a click. */
const clickPixels = 4;
const metersPerSecond = 6;
const shiftFactor = 4;
const zoomPerWheel = 1.0015;
const defaultFov = Math.PI / 3;
/** Enough objects to know where the scene is. */
const maxSamples = 120;

const moveKeys = { KeyD: [0, 1], KeyA: [0, -1], KeyE: [1, 1], KeyQ: [1, -1], KeyW: [2, 1], KeyS: [2, -1] };
const lookKeys = { ArrowRight: [0, 1], ArrowLeft: [0, -1], ArrowUp: [1, 1], ArrowDown: [1, -1] };

const clamp = (value, least, most) => Math.min(most, Math.max(least, value));

/** The directions of a camera in the scene. */
export function directions({ yaw, pitch }) {
	const [sinYaw, cosYaw, sinPitch, cosPitch] = [Math.sin(yaw), Math.cos(yaw), Math.sin(pitch), Math.cos(pitch)];
	return {
		right: [cosYaw, 0, -sinYaw],
		up: [-sinYaw * sinPitch, cosPitch, -cosYaw * sinPitch],
		forward: [sinYaw * cosPitch, sinPitch, cosYaw * cosPitch],
	};
}

/**
 * The sphere around the middle 80 % of some spheres. The largest box would be useless, because nearly every game has a sky that is
 * a ball around everything, and objects that wait far away. Null when there is nothing.
 */
export function findMiddle(spheres) {
	if (spheres.length === 0) {
		return null;
	}
	const sorted = values => Float64Array.from(values).sort();
	const radii = sorted(spheres.map(sphere => sphere.radius));
	const usual = radii[Math.floor((radii.length - 1) / 2)];
	const inside = spheres.filter(sphere => sphere.radius <= 50 * usual);
	const left = Math.floor(inside.length / 10);
	const right = inside.length - 1 - left;
	const large = sorted(inside.map(sphere => sphere.radius))[right];
	const center = [0, 0, 0];
	const box = [0, 0, 0];
	const between = [0, 0, 0];
	for (let axis = 0; axis < 3; axis++) {
		const low = sorted(inside.map(sphere => sphere.center[axis] - sphere.radius))[left];
		const high = sorted(inside.map(sphere => sphere.center[axis] + sphere.radius))[right];
		const centers = sorted(inside.map(sphere => sphere.center[axis]));
		center[axis] = (low + high) / 2;
		box[axis] = (high - low) / 2;
		between[axis] = (centers[right] - centers[left]) / 2;
	}
	// The corners of the box are empty when there are only a few objects.
	return { center, radius: Math.min(Math.hypot(...box), Math.hypot(...between) + large) };
}

/** The place of an object. */
export function placeOf(scene, object) {
	return [3, 7, 11].map(column => scene.worlds[12 * object + column]);
}

/** The objects that the game shows, each time one of their renderers is drawn. */
function* shownObjects(scene) {
	for (const { first, shown } of scene.groups) {
		for (let i = first; i < first + shown; i++) {
			yield scene.instances[2 * i];
		}
	}
}

/**
 * Finds the first view, from nothing but the places of the objects, because no mesh is there yet.
 *
 * It is the main camera of the game when that one sees something, else a view on the middle of everything.
 * `guessed` says which of the two views are not from the game, so they can be better when the meshes are known.
 */
export function findStart(scene, aspect) {
	const { cameras, prefab } = scene.header;
	const count = scene.groups.reduce((sum, group) => {
		sum[group.order > 0 ? 'sprites' : 'others'] += group.shown;
		return sum;
	}, { sprites: 0, others: 0 });
	const isFlat = count.sprites > count.others;
	const spheres = Array.from(shownObjects(scene), object => ({ center: placeOf(scene, object), radius: 0 }));
	const middle = findMiddle(spheres) ?? { center: [0, 0, 0], radius: 0 };
	const front = spheres.reduce((least, { center }) => Math.min(least, center[2]), middle.center[2]);

	// People look at the front of a character, and that is where its z axis points.
	const yaw = prefab && !isFlat ? Math.PI - 0.5 : 0;
	const views = {
		'3d': lookAt(middle, { yaw, pitch: -0.6, fov: defaultFov, height: null }, aspect),
		'2d': lookAt(middle, { position: [0, 0, front - 10], yaw: 0, pitch: 0, fov: defaultFov, height: 1 }, aspect),
	};
	const guessed = { '3d': true, '2d': true };

	const main = cameras[0];
	if (main !== undefined) {
		const position = placeOf(scene, main.object);
		const [x, y, z] = [2, 6, 10].map(column => scene.worlds[12 * main.object + column]);
		const length = Math.hypot(x, y, z);
		const camera = {
			position,
			yaw: Math.atan2(x, z),
			pitch: clamp(Math.asin(clamp(y / length, -1, 1)), -steepestPitch, steepestPitch),
			fov: main.orthographic ? defaultFov : clamp(main.fov, 20, 100) * Math.PI / 180,
			height: null,
		};
		if (length > 0 && seesOne(camera, spheres, aspect)) {
			views['3d'] = camera;
			guessed['3d'] = false;
		}
		const flat = { ...views['2d'], position: [position[0], position[1], front - 10], height: main.size };
		if (main.orthographic && main.size > 0 && seesOne(flat, spheres, aspect)) {
			views['2d'] = flat;
			guessed['2d'] = false;
		}
	}
	return { mode: isFlat && (main === undefined || main.orthographic) ? '2d' : '3d', views, guessed, radius: middle.radius };
}

/** Whether the middle of one of the spheres is in the picture. */
function seesOne(camera, spheres, aspect) {
	const { right, up, forward } = directions(camera);
	const slope = Math.tan(camera.fov / 2);
	return spheres.some(({ center }) => {
		const way = center.map((value, axis) => value - camera.position[axis]);
		const [x, y, depth] = [right, up, forward].map(direction => dot(way, direction));
		const height = camera.height ?? depth * slope;
		return depth > 0 && Math.abs(x) <= height * aspect && Math.abs(y) <= height;
	});
}

/** A camera with the same angles that has a sphere in its picture. */
function lookAt({ center, radius }, camera, aspect) {
	const size = radius > 0 ? radius : 1;
	if (camera.height !== null) {
		return { ...camera, position: [center[0], center[1], camera.position[2]], height: size * 1.1 / Math.min(1, aspect) };
	}
	const { forward } = directions(camera);
	const slope = Math.tan(camera.fov / 2) * Math.min(1, aspect);
	const distance = size / Math.sin(Math.atan(slope)) * 1.05;
	return { ...camera, position: center.map((value, axis) => value - forward[axis] * distance) };
}

function dot(a, b) {
	return a[0] * b[0] + a[1] * b[1] + a[2] * b[2];
}

/** The camera of the picture. `camera` is a new object whenever the view changes between 3D and 2D. */
export class CameraControls {
	camera = { position: [0, 2, -10], yaw: 0, pitch: 0, fov: defaultFov, height: null };

	#canvas;
	#state;
	#renderer;
	#views = { '3d': this.camera, '2d': { ...this.camera, height: 5 } };
	#guessed = { '3d': false, '2d': false };
	#keys = new Set();
	#drag = null;
	#flight = null;
	/** Where the last click was and what it selected. */
	#lastClick = null;
	#moved = true;
	#metersPerSecond = metersPerSecond;
	#speed = 1;

	constructor(canvas, state, renderer) {
		this.#canvas = canvas;
		this.#state = state;
		this.#renderer = renderer;
		canvas.addEventListener('pointerdown', event => this.#pointerDown(event));
		canvas.addEventListener('pointermove', event => this.#pointerMove(event));
		canvas.addEventListener('click', event => this.#click(event));
		canvas.addEventListener('wheel', event => this.#wheel(event), { passive: false });
		canvas.addEventListener('contextmenu', event => event.preventDefault());
		canvas.addEventListener('mousedown', event => {
			if (event.button === 1) {
				// The middle button would start the scrolling of the browser. Without that, nobody else gives the picture the focus.
				event.preventDefault();
				canvas.focus({ preventScroll: true });
			}
		});
		this.listen(canvas);
		state.addEventListener('option', ({ detail: { name, value } }) => {
			if (name === 'mode') {
				this.#flight = null;
				this.camera = this.#views[value];
				this.#change(false);
			}
		});
	}

	/** Takes the keys of an element while it has the focus, except those that it used itself. */
	listen(element) {
		element.addEventListener('keydown', event => this.#keyDown(event));
		element.addEventListener('keyup', event => this.#keys.delete(event.code));
		element.addEventListener('blur', () => this.#keys.clear());
	}

	/** Goes to the first view of a scene, and chooses between 3D and 2D. */
	start(scene) {
		const { mode, views, guessed, radius } = findStart(scene, this.#aspect());
		this.#views = views;
		this.#guessed = guessed;
		this.#setSize(radius);
		this.#state.setOption('mode', mode);
	}

	/** Makes the first view better when meshes have arrived, unless it is from the game or somebody moved already. */
	refine() {
		const { scene, options } = this.#state;
		if (!this.#guessed['3d'] && !this.#guessed['2d']) {
			return;
		}
		const objects = [...new Set(shownObjects(scene))];
		const step = Math.max(1, objects.length / maxSamples);
		const spheres = [];
		for (let i = 0; i < objects.length; i += step) {
			const bounds = this.#renderer.bounds(objects[Math.floor(i)]);
			if (bounds !== null) {
				spheres.push({ center: Array.from(bounds.center), radius: bounds.radius });
			}
		}
		const middle = findMiddle(spheres);
		if (middle === null) {
			return;
		}
		this.#setSize(middle.radius);
		for (const mode of ['3d', '2d']) {
			if (this.#guessed[mode]) {
				this.#views[mode] = lookAt(middle, this.#views[mode], this.#aspect());
			}
		}
		this.camera = this.#views[options.mode];
		this.#moved = true;
	}

	/** Moves until the sphere fills the picture, in the direction of now. */
	flyTo(bounds) {
		const target = lookAt({ center: Array.from(bounds.center), radius: Math.max(bounds.radius, 0.05) }, this.camera, this.#aspect());
		this.#change();
		this.#flight = { from: { ...this.camera }, to: target, time: globalThis.matchMedia?.('(prefers-reduced-motion: reduce)').matches ? flightSeconds : 0 };
	}

	/** Flies to an object that has nothing to see. */
	flyToPlace(object) {
		this.flyTo({ center: placeOf(this.#state.scene, object), radius: this.#metersPerSecond / metersPerSecond });
	}

	/** Moves on. Returns whether the camera is somewhere else than the last time. */
	update(seconds) {
		if (this.#flight !== null) {
			this.#fly(seconds);
		}
		if (this.#keys.size > 0) {
			this.#useKeys(seconds);
		}
		const moved = this.#moved;
		this.#moved = false;
		return moved;
	}

	#fly(seconds) {
		const { from, to } = this.#flight;
		const time = this.#flight.time += seconds;
		const part = Math.min(1, time / flightSeconds);
		const smooth = part * part * (3 - 2 * part);
		const between = (a, b) => part === 1 ? b : a + (b - a) * smooth;
		this.camera.position = from.position.map((value, axis) => between(value, to.position[axis]));
		if (to.height !== null) {
			this.camera.height = between(from.height, to.height);
		}
		this.#moved = true;
		if (part === 1) {
			this.#flight = null;
		}
	}

	#useKeys(seconds) {
		const move = [0, 0, 0];
		const look = [0, 0];
		for (const key of this.#keys) {
			if (key in moveKeys) {
				move[moveKeys[key][0]] += moveKeys[key][1];
			} else if (key in lookKeys) {
				look[lookKeys[key][0]] += lookKeys[key][1];
			}
		}
		const fast = this.#keys.has('ShiftLeft') || this.#keys.has('ShiftRight') ? shiftFactor : 1;
		if (this.camera.height !== null) {
			// Forward is up here, and up and down are nearer and farther.
			const distance = this.camera.height * this.#speed * fast * seconds;
			const [x, y] = [move[0] + look[0], move[2] + look[1]];
			if (x !== 0 || y !== 0) {
				this.#shift([x * distance, y * distance, 0]);
			}
			if (move[1] !== 0) {
				this.#zoom(Math.pow(0.4, move[1] * fast * seconds), 0, 0);
			}
			return;
		}
		if (look[0] !== 0 || look[1] !== 0) {
			this.#turn(look[0] * radiansPerSecond * seconds, look[1] * radiansPerSecond * seconds);
		}
		if (move.some(value => value !== 0)) {
			const { right, forward } = directions(this.camera);
			const distance = this.#metersPerSecond * this.#speed * fast * seconds / Math.hypot(...move);
			this.#shift([0, 1, 2].map(axis => (right[axis] * move[0] + (axis === 1 ? move[1] : 0) + forward[axis] * move[2]) * distance));
		}
	}

	#keyDown(event) {
		// Everything with these keys belongs to the browser.
		if (event.defaultPrevented || event.ctrlKey || event.altKey || event.metaKey) {
			return;
		}
		const { selected, scene } = this.#state;
		switch (event.code) {
			case 'KeyF':
				if (selected >= 0) {
					this.#state.select(selected, { fly: true });
				}
				break;
			case 'KeyH':
				if (event.repeat || scene === null) {
					return;
				}
				if (event.shiftKey) {
					this.#state.showAll();
				} else if (selected >= 0) {
					this.#state.toggleHidden(selected);
				}
				break;
			case 'Escape':
				this.#state.select(-1);
				break;
			case 'ShiftLeft':
			case 'ShiftRight':
				this.#keys.add(event.code);
				return;
			default:
				if (!(event.code in moveKeys) && !(event.code in lookKeys)) {
					return;
				}
				this.#keys.add(event.code);
				break;
		}
		event.preventDefault();
	}

	#pointerDown(event) {
		this.#canvas.setPointerCapture(event.pointerId);
		this.#drag = { id: event.pointerId, x: event.clientX, y: event.clientY, distance: 0 };
	}

	#pointerMove(event) {
		const drag = this.#drag;
		if (drag === null || drag.id !== event.pointerId || event.buttons === 0) {
			return;
		}
		const x = event.clientX - drag.x;
		const y = event.clientY - drag.y;
		const isLeft = (event.buttons & 6) === 0;
		if (isLeft && drag.distance === 0 && Math.hypot(x, y) < clickPixels) {
			// A hand that shakes while it clicks does not turn the picture.
			return;
		}
		drag.distance += Math.hypot(x, y);
		drag.x = event.clientX;
		drag.y = event.clientY;
		if (this.camera.height !== null) {
			const perPixel = 2 * this.camera.height / this.#canvas.clientHeight;
			this.#shift([-x * perPixel, y * perPixel, 0]);
		} else if (event.buttons & 4) {
			const { right, up } = directions(this.camera);
			const perPixel = this.#metersPerSecond * this.#speed / 300;
			this.#shift([0, 1, 2].map(axis => (up[axis] * y - right[axis] * x) * perPixel));
		} else {
			this.#turn(x * radiansPerPixel, -y * radiansPerPixel);
		}
	}

	#click(event) {
		if (this.#drag !== null && this.#drag.distance >= clickPixels) {
			return;
		}
		const { selected } = this.#state;
		const last = this.#lastClick;
		if (event.detail > 1) {
			// The second half of a double click. The first half selected the object, so this one must not go on to the one behind it.
			if (event.detail === 2 && last !== null && last.object === selected) {
				this.#state.select(selected, { fly: true });
			}
			return;
		}
		const { left, top } = this.#canvas.getBoundingClientRect();
		const x = event.clientX - left;
		const y = event.clientY - top;
		const hits = [...new Set(this.#renderer.pick(this.camera, x, y).map(hit => hit.object))];
		if (hits.length === 0) {
			this.#lastClick = null;
			return;
		}
		const isSamePlace = last !== null && Math.hypot(last.x - x, last.y - y) < clickPixels;
		const object = hits[isSamePlace ? (hits.indexOf(selected) + 1) % hits.length : 0];
		this.#lastClick = { x, y, object };
		this.#state.select(object);
	}

	#wheel(event) {
		event.preventDefault();
		const pixels = event.deltaY * [1, 33, this.#canvas.clientHeight][event.deltaMode];
		const factor = Math.pow(zoomPerWheel, pixels);
		if (this.camera.height !== null) {
			const { left, top, width, height } = this.#canvas.getBoundingClientRect();
			this.#zoom(factor, (event.clientX - left) / width * 2 - 1, 1 - (event.clientY - top) / height * 2);
		} else {
			this.#speed = clamp(this.#speed / factor, 0.02, 100);
			this.#state.setOption('speed', this.#speed);
		}
	}

	/** Changes the size of the 2D view. The point at x, y (from -1 to 1) stays where it is. */
	#zoom(factor, x, y) {
		const height = clamp(this.camera.height * factor, 1e-3, 1e5);
		const less = this.camera.height - height;
		this.camera.height = height;
		this.#shift([x * less * this.#aspect(), y * less, 0]);
	}

	#turn(yaw, pitch) {
		this.camera.yaw += yaw;
		this.camera.pitch = clamp(this.camera.pitch + pitch, -steepestPitch, steepestPitch);
		this.#change();
	}

	#shift(way) {
		this.camera.position = this.camera.position.map((value, axis) => value + way[axis]);
		this.#change();
	}

	/** Somebody moved the camera, so nothing else may move it now, and the next click is a new one. */
	#change(byHand = true) {
		this.#moved = true;
		this.#lastClick = null;
		if (byHand) {
			this.#flight = null;
			this.#guessed[this.camera.height === null ? '3d' : '2d'] = false;
		}
	}

	/** People walk through a level, but fly around a cup or over a country. */
	#setSize(radius) {
		this.#metersPerSecond = radius > 0 ? Math.max(Math.min(metersPerSecond, radius), radius / 50) : metersPerSecond;
	}

	#aspect() {
		return this.#canvas.clientWidth / this.#canvas.clientHeight || 1;
	}
}
