// The whole page: that the parts are really connected. Each one has its own tests.

import assert from 'node:assert/strict';
import { beforeEach, test } from 'node:test';

/** An element with just enough for the page. */
class FakeElement extends EventTarget {
	value = '';
	checked = false;
	hidden = false;
	dataset = {};
	style = { setProperty: () => {} };
	classList = { toggle: () => {} };
	clientWidth = 160;
	clientHeight = 90;
	childNodes = [];
	getContext() { return card; }
	setAttribute() {}
	removeAttribute() {}
	append(...nodes) { this.childNodes.push(...nodes); }
	replaceChildren(...nodes) { this.childNodes = nodes; }
	querySelector() { return new FakeElement(); }
	querySelectorAll() { return []; }
	getBoundingClientRect() { return { left: 0, top: 0, width: 160, height: 90 }; }
}

/** A graphics card that draws nothing. Every picture has the brightness of `pictures`, one after the other. */
const card = new Proxy({}, {
	get: (_, name) => name === name.toUpperCase() ? name : ({
		isContextLost: () => false,
		getExtension: () => null,
		getShaderParameter: () => true,
		getProgramParameter: (_, parameter) => parameter === 'LINK_STATUS' ? true : 0,
		readPixels: (x, y, width, height, format, type, data) => { data.fill(pictures.shift() ?? assert.fail('nobody expected another look')); },
	})[name] ?? (() => ({})),
});

let elements;
let frames;
let pictures;
let saved;
let time = 0;

beforeEach(() => {
	elements = new Map();
	frames = [];
	pictures = [];
	saved = new Map();
	globalThis.document = Object.assign(new EventTarget(), {
		body: Object.assign(new FakeElement(), { dataset: { query: 'Path=x', texts: JSON.stringify({ empty: 'Nothing.', status: '{0}', status_drawn: '{0}', missing: '{0}', help_text: 'Help' }) } }),
		getElementById: id => elements.get(id) ?? elements.set(id, new FakeElement()).get(id),
		createElement: () => new FakeElement(),
	});
	globalThis.sessionStorage = { getItem: key => saved.get(key) ?? null, setItem: (key, value) => saved.set(key, value) };
	globalThis.requestAnimationFrame = frame => frames.push(frame);
	globalThis.fetch = async () => new Response(createScene());
});

/** A scene with one object, which is a lamp. */
function createScene() {
	const black = [0, 0, 0];
	const header = {
		token: 't', linear: true, pipeline: 'urp', materials: [], textures: [], lightmaps: [], chunks: [], groups: [], classes: [], cameras: [], counts: {}, missing: [],
		lights: [{ type: 'directional', object: 0, color: [1, 1, 1], intensity: 1, range: 10, spot: 0, innerSpot: 0, layers: -1, mask: -1 }],
		environment: { ambient: 3, sky: black, equator: black, ground: black, ambientIntensity: 1, fog: { mode: 0, color: black, density: 0, start: 0, end: 1 } },
	};
	const sections = [
		[1, new TextEncoder().encode(JSON.stringify(header))], [2, Int32Array.of(-1)], [3, Uint8Array.of(3)], [4, Uint32Array.of(0, 4)], [5, new TextEncoder().encode('Lamp')],
		[6, Float32Array.of(1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0)], [7, new Int32Array(0)], [8, new Float32Array(0)], [9, new Uint8Array(0)], [10, Uint32Array.of(0, 0)], [11, new Uint16Array(0)], [12, new Uint8Array(0)],
	];
	const parts = [Int32Array.of(0x56535241, 1)];
	for (const [kind, data] of sections) {
		parts.push(Int32Array.of(kind, data.byteLength), data, new Uint8Array((8 - data.byteLength % 8) % 8));
	}
	return new Blob(parts);
}

/** Loads the page again and waits until its scene is open. The page says then that there is nothing to draw in it. */
async function openPage() {
	await import(`./scene_viewer_main.js?${++time}`);
	const message = () => elements.get('sv-message').childNodes[0]?.childNodes[0];
	for (let i = 0; i < 2000 && message() === undefined; i++) {
		await new Promise(resolve => { setTimeout(resolve, 1); });
	}
	assert.equal(message(), 'Nothing.');
	return elements.get('sv-light');
}

/** Lets the browser draw some pictures, each one 0.2 seconds after the last. */
function draw(count) {
	for (let i = 0; i < count; i++) {
		time += 200;
		frames.splice(0).forEach(frame => frame(performance.now() + time));
	}
}

test('the page starts with the light of the game and leaves it when nothing can be seen', async () => {
	const light = await openPage();
	assert.equal(light.value, 'game');

	pictures = [200, 1];
	draw(10);

	assert.deepEqual([light.value, pictures.length], ['bright', 0]);
	assert.equal(saved.size, 0);
});

test('the page keeps the light of the game when it can be seen', async () => {
	const light = await openPage();

	pictures = [200, 150];
	draw(10);

	assert.deepEqual([light.value, pictures.length], ['game', 0]);
});

test('what somebody chooses in the list is there for the next scene', async () => {
	const light = await openPage();
	light.value = 'colors';
	light.dispatchEvent(new Event('change'));
	draw(10);

	elements.clear();
	assert.equal((await openPage()).value, 'colors');
});
