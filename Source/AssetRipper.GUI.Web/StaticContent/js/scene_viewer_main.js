// Starts the scene viewer: loads the description of the scene, connects the parts and draws when something changed.

import { CameraControls } from './scene_viewer_camera.js';
import { CodeView } from './scene_viewer_code.js';
import { create } from './scene_viewer_dom.js';
import { FormatError, parseScene } from './scene_viewer_format.js';
import { LightChoice, canShowGameLight } from './scene_viewer_light_choice.js';
import { Loader } from './scene_viewer_loader.js';
import { Panel } from './scene_viewer_panel.js';
import { Renderer } from './scene_viewer_renderer.js';
import { isEmpty } from './scene_viewer_selection.js';
import { ViewerState } from './scene_viewer_state.js';
import { Message, StatusLine } from './scene_viewer_status.js';
import { Tree } from './scene_viewer_tree.js';

/** Milliseconds between two looks at how much is loaded. */
const progressInterval = 100;
/** After so many milliseconds it flies to what is there of an object. */
const patience = 1000;

const element = id => document.getElementById(id);
const state = new ViewerState(document.body.dataset);
const { texts } = state;
const canvas = element('sv-canvas');

const message = new Message(element('sv-message'), state, () => loader.loadRest());
const codeView = new CodeView(element('sv-code'), state);
// The tree is first, so that it gets a key before the camera does.
new Tree(element('sv-tree'), element('sv-search'), state);
new Panel(element('sv-panel'), state, codeView);
new StatusLine(element('sv-status'), state);

const lightChoice = new LightChoice(light => state.setOption('light', light));
let renderer = null;
let controls = null;
let loader = null;
try {
	renderer = new Renderer(canvas, state);
	controls = new CameraControls(canvas, state, renderer);
	controls.listen(element('sv-tree'));
	loader = new Loader(state, renderer);
} catch (error) {
	// Everything around the picture still works.
	message.show(error.code === 'no-webgl' ? texts.no_webgl : error.message);
}

connectBar();
connectSides();
connectHelp();
if (renderer !== null) {
	connectPicture();
}
start();

async function start() {
	const wait = setTimeout(() => renderer !== null && message.showWaiting(), 200);
	let response;
	let answer;
	try {
		response = await fetch(state.url('Scene.bin'));
		answer = await (response.ok ? response.arrayBuffer() : response.text());
	} catch {
		message.show(texts.offline, ['reload']);
		return;
	} finally {
		clearTimeout(wait);
	}
	if (!response.ok) {
		message.show(answer, ['reload', 'to_list']);
		return;
	}
	try {
		openScene(parseScene(answer));
	} catch (error) {
		message.show(error.message, ['reload']);
		if (error instanceof FormatError) {
			return;
		}
		throw error;
	}
	await selectRequested();
}

function openScene(scene) {
	element('sv-light').querySelector('[value="game"]').disabled = !canShowGameLight(scene.header);
	state.setScene(scene);
	lightChoice.open(scene.header);
	if (renderer === null) {
		return;
	}
	renderer.setScene(scene);
	controls.start(scene);
	loader.start();
	if (isEmpty(scene)) {
		message.show(texts.empty, ['to_list']);
	} else {
		message.show('');
	}
}

/** The page can be opened for an asset, then its object is selected. */
async function selectRequested() {
	if (state.requested === '') {
		return;
	}
	try {
		const response = await fetch(state.url('Object.json', { Asset: state.requested }));
		if (response.ok) {
			state.select((await response.json()).index, { fly: true });
		} else {
			message.show(await response.text(), ['close']);
		}
	} catch {
		message.show(texts.offline, ['reload']);
	}
}

/** Draws when something changed, and flies to what is selected. */
function connectPicture() {
	let before = performance.now();
	let target = -1;
	state.addEventListener('select', async ({ detail: { object, fly } }) => {
		target = fly ? object : -1;
		const ready = loader.needObject(object);
		if (!fly) {
			return;
		}
		// The way to a part of something large is better than a long time without an answer.
		await Promise.race([ready, new Promise(resolve => { setTimeout(resolve, patience); })]);
		if (target === object && renderer.bounds(object) === null) {
			await ready;
		}
		if (target !== object) {
			return;
		}
		target = -1;
		const bounds = renderer.bounds(object);
		if (bounds === null) {
			controls.flyToPlace(object);
		} else {
			controls.flyTo(bounds);
		}
	});

	let lastLook = 0;
	let lastProgress;
	let lastMeshes = 0;
	const showProgress = () => {
		const { progress } = loader;
		const text = JSON.stringify(progress);
		if (text === lastProgress) {
			return;
		}
		lastProgress = text;
		state.setStats({ ...state.stats, ...progress });
		const [done, all] = state.stats.meshes ?? [0, 0];
		// The first meshes are the largest ones, and at the end everything is known. In between the picture stays still.
		if (done > lastMeshes && (lastMeshes === 0 || done === all)) {
			controls.refine();
		}
		lastMeshes = done;
	};

	const frame = time => {
		requestAnimationFrame(frame);
		const seconds = Math.min(Math.max(time - before, 0) / 1000, 0.1);
		before = time;
		if (state.scene === null) {
			return;
		}
		if (controls.update(seconds) || renderer.dirty) {
			const { wanted, ...numbers } = renderer.draw(controls.camera);
			loader.update(wanted);
			state.setStats({ ...state.stats, ...numbers });
		}
		if (time - lastLook > progressInterval) {
			lastLook = time;
			showProgress();
			lightChoice.look(loader.progress, light => renderer.measure(controls.camera, light));
		}
	};
	requestAnimationFrame(frame);
}

function connectBar() {
	const modes = [...element('sv-mode').querySelectorAll('button')];
	for (const mode of modes) {
		mode.addEventListener('click', () => state.setOption('mode', mode.dataset.mode));
	}
	const [light, fog, colors] = ['sv-light', 'sv-fog', 'sv-colors'].map(element);
	state.addEventListener('option', ({ detail: { name, value } }) => {
		if (name === 'mode') {
			modes.forEach(mode => mode.setAttribute('aria-pressed', mode.dataset.mode === value));
		} else if (name === 'light') {
			light.value = value;
		}
	});
	light.addEventListener('change', () => lightChoice.choose(light.value));
	fog.addEventListener('change', () => state.setOption('fog', fog.checked));
	colors.addEventListener('change', () => state.setOption('vertexColors', colors.checked));
	// A browser can remember them when the page is loaded again.
	light.value = state.options.light;
	fog.checked = state.options.fog;
	colors.checked = state.options.vertexColors;
}

/** A button at each side of the picture closes what is beside it. */
function connectSides() {
	for (const [id, name, [openSign, closedSign]] of [['sv-left', 'sv-handle-left', '\u2039\u203a'], ['sv-panel', 'sv-handle-right', '\u203a\u2039']]) {
		const side = element(id);
		const handle = create('button', { type: 'button', className: `sv-handle ${name}`, 'aria-controls': id });
		const update = () => {
			handle.textContent = side.hidden ? closedSign : openSign;
			handle.title = side.hidden ? texts.unhide : texts.hide;
			handle.setAttribute('aria-expanded', !side.hidden);
		};
		handle.addEventListener('click', () => {
			side.hidden = !side.hidden;
			update();
		});
		update();
		element('sv-view').append(handle);
	}
}

function connectHelp() {
	const help = element('sv-help');
	const text = create('div', { id: 'sv-help-text', hidden: true, role: 'note' }, texts.help_text);
	element('sv-view').append(text);
	const setOpen = isOpen => {
		text.hidden = !isOpen;
		help.setAttribute('aria-expanded', isOpen);
	};
	help.setAttribute('aria-controls', text.id);
	help.addEventListener('click', () => setOpen(text.hidden));
	document.addEventListener('keydown', event => {
		if (event.key === 'Escape') {
			setOpen(false);
		}
	});
}
