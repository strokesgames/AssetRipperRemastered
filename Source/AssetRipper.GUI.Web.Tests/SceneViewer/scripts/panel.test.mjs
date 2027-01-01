// Everything around the picture that makes elements: the details, the C#, the rows of the tree, the status line and the messages.

import assert from 'node:assert/strict';
import { beforeEach, test } from 'node:test';
import { CodeView, colorCode } from './scene_viewer_code.js';
import { format } from './scene_viewer_dom.js';
import { filterRows } from './scene_viewer_list.js';
import { Panel, fileNameOf, toDegrees } from './scene_viewer_panel.js';
import { ViewerState } from './scene_viewer_state.js';
import { Message, StatusLine, collectMissing } from './scene_viewer_status.js';
import { Tree } from './scene_viewer_tree.js';

/** An element with only what the viewer uses. Text is only text here too: there is nothing that reads HTML. */
class FakeElement extends EventTarget {
	parentElement = null;
	childNodes = [];
	attributes = new Map();
	hidden = false;
	scrollTop = 0;
	clientHeight = 220;
	style = { setProperty: (name, value) => { this.style[name] = value; } };
	classList = {
		toggle: (name, isOn) => {
			const others = (this.className ?? '').split(' ').filter(other => other !== '' && other !== name);
			this.className = [...others, ...isOn ? [name] : []].join(' ');
		},
	};
	constructor(tag) { super(); this.tag = tag; }
	append(...nodes) {
		for (const node of nodes) {
			if (typeof node === 'object') { node.parentElement = this; }
			this.childNodes.push(typeof node === 'object' ? node : String(node));
		}
	}
	replaceChildren(...nodes) { this.childNodes = []; this.append(...nodes); }
	get lastChild() { return this.childNodes.at(-1); }
	get textContent() { return this.childNodes.map(node => node.textContent ?? node).join(''); }
	set textContent(text) { this.childNodes = text === '' ? [] : [String(text)]; }
	setAttribute(name, value) { this.attributes.set(name, String(value)); }
	getAttribute(name) { return this.attributes.get(name) ?? null; }
	removeAttribute(name) { this.attributes.delete(name); if (name === 'open') { this.open = false; } }
	closest(selector) {
		const matches = selector.startsWith('.') ? (this.className ?? '').split(' ').includes(selector.slice(1)) : this.tag === selector;
		return matches ? this : this.parentElement?.closest(selector) ?? null;
	}
	focus() { document.activeElement = this; }
	click() { clicked.push(this); this.send('click', { detail: 1 }); }
	/** Sends an event that rises to the parents, except toggle, like in a browser. */
	send(type, properties = {}) {
		let isPrevented = false;
		for (let element = this; element !== null; element = type === 'toggle' ? null : element.parentElement) {
			const event = new Event(type, { cancelable: true });
			Object.defineProperty(event, 'target', { value: this });
			Object.assign(event, { ctrlKey: false, altKey: false, metaKey: false }, properties);
			element.dispatchEvent(event);
			isPrevented ||= event.defaultPrevented;
		}
		return isPrevented;
	}
	/** All elements below with a tag or a class. */
	all(selector) {
		return this.childNodes.filter(node => typeof node === 'object').flatMap(node => [
			...(selector === '*' || node.tag === selector || (node.className ?? '').split(' ').includes(selector.slice(1)) && selector.startsWith('.') ? [node] : []),
			...node.all(selector),
		]);
	}
	/** Opens every closed part, like somebody who clicks on all of them. */
	openAll() {
		for (const details of this.all('details').filter(details => !details.open)) {
			details.open = true;
			details.send('toggle');
			details.openAll();
		}
	}
	button(text) { return this.all('button').find(button => button.textContent === text) ?? assert.fail(`no button ${text}`); }
}

const hostile = '<img src=x onerror=alert(1)>';
/** Every text is its own name, so the tests say which one it is. */
const texts = JSON.stringify(Object.fromEntries(['fly', 'hide', 'unhide', 'save', 'save_object', 'page', 'code', 'code_wait', 'code_busy', 'copy', 'close', 'reload', 'to_list', 'load_rest',
	'fields', 'fields_cut', 'none', 'mesh', 'materials', 'help_text', 'offline', 'gone', 'saving', 'no_results', 'why_off', 'why_nothing', 'missing_terrain', 'missing_mesh', 'missing_text',
	'text', 'text_empty', 'text_note', 'text_letters']
	.map(name => [name, name]).concat([['unnamed', '(no name)'], ['save_root', 'all of {0}'], ['list', '{0} entries'], ['material_note', 'color from {0}'],
		['status', '{0} objects'], ['status_drawn', '{0} drawn {1} {2}k'], ['status_loading', '{0} of {1}'], ['status_textures', '{0} of {1} textures'], ['missing', '{0} missing']])));

// Nobody waits here for a timer that only cleans up.
const { setTimeout: startTimer } = globalThis;
globalThis.setTimeout = (action, time) => {
	const timer = startTimer(action, time);
	return time > 1000 ? timer.unref() : timer;
};

let clicked;
let answers;
let requests;

beforeEach(() => {
	clicked = [];
	requests = [];
	answers = new Map();
	globalThis.document = { createElement: tag => new FakeElement(tag), activeElement: null };
	// Each request waits for its answer in `answers`, by the part of the address before the question mark or the whole one.
	globalThis.fetch = async (url, { signal } = {}) => {
		requests.push(url);
		const name = url.replace(/^.*\//, '').replace(/\?.*$/, '');
		const answer = await (answers.get(url) ?? answers.get(name) ?? assert.fail(`nobody expected ${url}`));
		signal?.throwIfAborted();
		if (answer instanceof Error) {
			throw answer;
		}
		return answer;
	};
});

const json = value => Response.json(value);
const settle = () => new Promise(resolve => { setTimeout(resolve, 5); });

function createState(names = ['Level', hostile, 'Fence']) {
	const state = new ViewerState({ query: 'Path=x', texts });
	const scene = {
		count: names.length, parents: Int32Array.from(names, (_, i) => i - 1 && i > 1 ? 0 : i - 1), flags: new Uint8Array(names.length).fill(3), name: i => names[i], classesOf: () => ['Transform'],
		instances: new Int32Array(0), header: { token: 't', counts: {}, missing: [] },
	};
	return { state, open: () => state.setScene(scene), scene };
}

const link = (name, type, more) => ({ name, class: type, url: `/Assets/View?Path=${name.length}`, ...more });

function createDetails(more = {}) {
	return {
		index: 1, name: hostile, ancestors: [0], on: true, why: null, layer: 3, tag: 'Shop', url: '/Assets/View?Path=1', root: { index: 0, name: 'Level', skinned: false },
		components: [], mesh: null, materials: [], ...more,
	};
}

const component = (type, fields, more) => ({ class: type, url: '/Assets/View?Path=c', on: true, problem: null, cut: false, fields, ...more });
const script = (fields, more) => component('HatShop', fields, { script: { name: 'HatShop', namespace: 'Shops', assembly: 'Game', url: '/Assets/View?Path=s', code: '/SceneViewer/Script.cs?Path=s' }, ...more });

/** Selects object 1 and gives its panel. */
async function show(details, codeView = null, parts = {}) {
	const element = new FakeElement('aside');
	const { state, open, scene } = createState();
	Object.assign(scene, parts);
	new Panel(element, state, codeView);
	open();
	answers.set('Object.json', json(details));
	state.select(1);
	await settle();
	return { element, state };
}

/** The rows of all fields as "name: value". */
const rows = element => element.all('tr').map(({ childNodes: [name, value] }) => `${name.textContent}: ${value.textContent}`);

test('names from the game are only text', async () => {
	const { element } = await show(createDetails({
		root: { index: 0, name: hostile, skinned: false },
		components: [script([{ n: hostile, v: hostile }, { n: 'a', a: link(hostile, hostile) }], { class: hostile, problem: hostile })],
		materials: [{ name: hostile, url: '/m', shader: { name: hostile, url: '/s' }, color: [1, 0, 0, 1], colorProperty: hostile, textures: [{ property: hostile, name: hostile, url: '/t' }] }],
	}));
	element.openAll();
	assert.ok(element.textContent.split(hostile).length > 10, element.textContent);
	const tags = new Set(element.all('*').map(found => found.tag));
	assert.deepEqual([...tags].filter(tag => !['a', 'button', 'details', 'div', 'h2', 'p', 'span', 'summary', 'table', 'tbody', 'td', 'th', 'tr'].includes(tag)), []);
	assert.deepEqual(element.all('a').map(a => a.href).filter(href => !href.startsWith('/')), [], 'names are in no address');
});

test('a class can have the name of something that every object in a script has', async () => {
	for (const name of ['constructor', 'toString', 'valueOf', '__proto__']) {
		const { element } = await show(createDetails({ components: [script([{ n: 'price', v: 4 }], { class: name })] }));
		assert.ok(rows(element).includes('price: 4'), name);
	}
});

test('every kind of field has its form', async () => {
	const { element } = await show(createDetails({
		components: [script([
			{ n: 'price', v: 4.5 }, { n: 'open', v: false }, { n: 'id', v: '9223372036854775807' }, { n: 'empty', v: '' }, { n: 'lines', v: 'a\nb\u202e' },
			{ n: 'owner', a: null },
			{ n: 'color', c: [{ n: 'r', v: 1 }, { n: 'g', v: 0.5 }, { n: 'b', v: 0 }, { n: 'a', v: 1 }] },
			{ n: 'place', c: [{ n: 'x', v: 1 }, { n: 'y', v: 2 }, { n: 'z', v: -3.5 }] },
			{ n: 'broken', c: [{ n: 'x', v: 'NaN' }, { n: 'y', v: 2 }] },
			{ n: 'nothing', l: 0, c: [] },
			{ n: 'items', l: 250, c: [{ n: '0', v: 7 }] },
		])],
	}));
	assert.deepEqual(rows(element), ['layer: 3', 'tag: Shop', 'price: 4.5', 'open: false', 'id: 9223372036854775807', 'empty: ""', 'lines: a\nb\u25a1', 'owner: none', 'color: 1, 0.5, 0, 1', 'place: 1, 2, -3.5',
		'broken: 2 entries', 'nothing: 0 entries', 'items: 250 entries'], 'lists are closed');
	assert.equal(element.all('.sv-swatch')[0].style.backgroundColor, 'rgba(255, 128, 0, 1)');

	element.openAll();
	assert.ok(rows(element).includes('0: 7'));
	assert.ok(rows(element).includes('x: NaN'));
	assert.ok(rows(element).at(-2).endsWith('fields_cut'), 'the other 249 are on the page');
});

test('important values are open and the rest is not', async () => {
	const { element } = await show(createDetails({
		components: [
			component('Transform', [{ n: 'm_Father', a: null }, { n: 'm_LocalRotation', c: [{ n: 'x', v: 0 }, { n: 'y', v: Math.SQRT1_2 }, { n: 'z', v: 0 }, { n: 'w', v: Math.SQRT1_2 }] }]),
			component('MeshRenderer', [{ n: 'm_CastShadows', v: 1 }], { on: false }),
		],
	}));
	assert.deepEqual(rows(element), ['layer: 3', 'tag: Shop', 'm_LocalRotation: 0\u00b0, 90\u00b0, 0\u00b0']);
	assert.equal(element.all('input').length, 1, 'the one that is off says so');
	element.openAll();
	assert.ok(rows(element).includes('m_Father: none'));
	assert.ok(rows(element).includes('m_CastShadows: 1'));
});

test('rotations are the degrees of Unity', () => {
	// Quaternion.Euler(30, 60, 90) and Quaternion.Euler(0, 180, 0)
	assert.deepEqual(toDegrees([0.5, 0.1830127, 0.5, 0.6830127]).map(Math.round), [30, 60, 90]);
	assert.deepEqual(toDegrees([0, 1, 0, 0]), [0, 180, 0]);
	assert.deepEqual(toDegrees([0, 0, 0, 1]), [0, 0, 0]);
});

test('an object of the scene is selected, and everything else opens a page', async () => {
	const { element, state } = await show(createDetails({ components: [script([{ n: 'door', a: link('Fence', 'GameObject', { object: 2 }) }, { n: 'icon', a: link('Icon', 'Texture2D') }])] }));
	const page = element.all('a').find(a => a.textContent === 'Icon');
	assert.deepEqual([page.href, page.target, page.rel], ['/Assets/View?Path=4', '_blank', 'noopener']);
	answers.set('Object.json', json(createDetails({ index: 2, name: 'Fence' })));
	element.button('Fence').click();
	assert.equal(state.selected, 2);
	await settle();
	element.button('Level').click();
	assert.equal(state.selected, 0, 'the way to the parent');
});

test('a late answer for something else is thrown away', async () => {
	const element = new FakeElement('aside');
	const { state, open } = createState();
	new Panel(element, state, null);
	open();
	let answerLate;
	answers.set('/SceneViewer/Object.json?Path=x&Token=t&Index=1', new Promise(resolve => { answerLate = resolve; }));
	answers.set('/SceneViewer/Object.json?Path=x&Token=t&Index=2', json(createDetails({ index: 2, name: 'Fence', tag: 'second' })));
	state.select(1);
	state.select(2);
	await settle();
	answerLate(json(createDetails({ tag: 'first' })));
	await settle();
	assert.ok(rows(element).includes('tag: second'));
	assert.ok(!rows(element).includes('tag: first'));

	const { length } = requests;
	state.select(2, { fly: true });
	assert.equal(requests.length, length, 'the same object again is no new question');
	state.select(-1);
	assert.equal(element.textContent, 'help_text');
});

test('an error of the details is a sentence, and can be asked again', async () => {
	const { element, state } = await show(createDetails());
	const problems = [];
	state.addEventListener('problem', ({ detail }) => problems.push(detail.kind));
	for (const [answer, sentence] of [[new Response('Broken.', { status: 500 }), 'Broken.'], [new TypeError('failed'), 'offline'], [new Response('Old.', { status: 410 }), 'gone']]) {
		answers.set('Object.json', answer);
		state.select(2);
		await settle();
		assert.ok(element.textContent.endsWith(sentence), element.textContent);
	}
	assert.deepEqual(problems, ['gone']);
});

test('the reason why something is not in the picture is there', async () => {
	const { element } = await show(createDetails({ why: 'off' }));
	assert.ok(element.textContent.includes('why_off'));
	assert.ok(!(await show(createDetails())).element.textContent.includes('why_'));
});

test('an object that only holds others does not say that there is nothing to draw', async () => {
	const says = async parts => (await show(createDetails({ why: 'nothing' }), null, parts)).element.textContent.includes('why_nothing');
	assert.ok(await says({}), 'nothing is anywhere');
	assert.ok(await says({ instances: Int32Array.of(2, 1) }), 'only the matrix is the one of the object, what is drawn belongs to another one');
	assert.ok(!await says({ instances: Int32Array.of(0, 0, 2, 2), parents: Int32Array.of(-1, 0, 1) }), 'there is something below it');
});

test('hiding is on the button and in the scene', async () => {
	const { element, state } = await show(createDetails());
	element.button('hide').click();
	assert.equal(state.hidden[1], 1);
	element.button('unhide').click();
	assert.equal(state.hidden[1], 0);
});

test('a saved model has the name that the program gives it', async () => {
	const addresses = [];
	URL.createObjectURL = blob => { addresses.push(blob.size); return 'blob:1'; };
	const { element } = await show(createDetails());
	answers.set('Model.glb', new Response('glTF', { headers: { 'Content-Disposition': "attachment; filename=\"__.glb\"; filename*=UTF-8''T%C3%BCr.glb", 'X-Viewer-Note': 'No%20skeleton.' } }));
	element.button('all of Level').click();
	assert.ok(element.textContent.startsWith('Level: saving'), element.textContent);
	assert.equal(element.button('save_object').disabled, true, 'one after the other');
	await settle();
	assert.ok(requests.at(-1).endsWith('Index=1&Whole=1'));
	assert.deepEqual([clicked.at(-1).href, clicked.at(-1).download, addresses], ['blob:1', 'T\u00fcr.glb', [4]]);
	assert.ok(element.textContent.startsWith('Level: No skeleton.'));
	assert.equal(element.button('save_object').disabled, false);
	assert.equal(fileNameOf(null, 'a.glb'), 'a.glb');
	assert.equal(fileNameOf('attachment; filename=chair.glb', 'a.glb'), 'chair.glb');
});

test('an error while saving is a sentence and no file', async () => {
	const { element } = await show(createDetails({ index: 0, root: { index: 0, name: 'Level', skinned: false } }));
	assert.throws(() => element.button('save_object'), 'there is only one way to save the object at the top');
	answers.set('Model.glb', new Response('Nothing can be saved.', { status: 500 }));
	element.button('save').click();
	await settle();
	assert.ok(element.textContent.startsWith(`${hostile}: Nothing can be saved.`));
	assert.deepEqual(clicked.filter(found => found.tag === 'a'), []);
});

function createCodeView() {
	const element = new FakeElement('div');
	element.hidden = true;
	const { state, open } = createState();
	const view = new CodeView(element, state);
	open();
	return { element, view };
}

test('the first code says that it takes a while', async () => {
	const { element, view } = createCodeView();
	const opener = document.activeElement = new FakeElement('button');
	let answer;
	answers.set('/code', new Promise(resolve => { answer = resolve; }));
	const shown = view.show('/code', 'Shops.HatShop');
	assert.equal(element.hidden, false);
	await new Promise(resolve => { setTimeout(resolve, 350); });
	assert.ok(element.textContent.includes('code_wait'));
	const code = `class A\r\n{\r\n\t// ${hostile}\r\n}\r\n`;
	answer(new Response(code));
	await shown;
	assert.ok(!element.textContent.includes('code_wait'));
	assert.equal(element.all('code')[0].textContent, code.replaceAll('\r', ''));
	assert.equal(element.all('.sv-lines')[0].textContent, '1\n2\n3\n4');
	assert.equal(element.send('keydown', { key: 'Escape' }), true);
	assert.deepEqual([element.hidden, document.activeElement === opener], [true, true]);
});

test('code that has to wait or cannot be made can be asked again', async () => {
	const { element, view } = createCodeView();
	answers.set('/code', new Response('Wait.', { status: 409 }));
	await view.show('/code', 'A');
	assert.ok(element.textContent.includes('code_busy'));
	answers.set('/code', new Response('The class is missing.', { status: 500 }));
	element.button('reload').click();
	await settle();
	assert.ok(element.textContent.includes('The class is missing.'));
	answers.set('/code', new TypeError('failed'));
	element.button('reload').click();
	await settle();
	assert.ok(element.textContent.includes('offline'));
	answers.set('/code', new Response('class A { }'));
	element.button('reload').click();
	await settle();
	assert.equal(element.all('code')[0].textContent, 'class A { }');
});

test('code with a table of numbers has no colors, and is there', async () => {
	const { element, view } = createCodeView();
	const code = `class Table { int[] numbers = { ${Array.from({ length: 70000 }, (_, i) => i).join(', ')} }; }`;
	answers.set('/code', new Response(code));

	await view.show('/code', 'Table');

	assert.equal(element.all('code')[0].textContent, code);
	assert.equal(element.all('span').length, 0);
	assert.ok(!element.textContent.includes('offline'));
});

test('late code does not come back after it was closed', async () => {
	const { element, view } = createCodeView();
	let answer;
	answers.set('/code', new Promise(resolve => { answer = resolve; }));
	const shown = view.show('/code', 'A');
	view.close();
	answer(new Response('class A { }'));
	await shown;
	assert.deepEqual([element.hidden, element.all('code').length], [true, 0]);
});

test('colors never change the code', () => {
	const code = 'public class A // "x"\n{\n\tstring s = "a\\"b//", v = @"end\\", w = $"{1}"; char c = \'"\'; int n = 0x1F + 12.5f; /* class\n */ @class\n\t"open\n}';
	const pieces = colorCode(code);
	assert.equal(pieces.map(([, text]) => text).join(''), code);
	const kinds = kind => pieces.filter(piece => piece[0] === kind).map(([, text]) => text);
	assert.deepEqual(kinds('comment'), ['// "x"', '/* class\n */']);
	assert.deepEqual(kinds('string'), ['"a\\"b//"', '@"end\\"', '$"{1}"', '\'"\'', '"open']);
	assert.deepEqual(kinds('number'), ['0x1F', '12.5f']);
	assert.deepEqual(kinds('keyword').slice(0, 3), ['public', 'class', 'string']);
});

function createTree(names) {
	const element = new FakeElement('div');
	const search = new FakeElement('input');
	search.value = '';
	const { state, open, scene } = createState(names);
	new Tree(element, search, state);
	const chosen = [];
	state.addEventListener('select', ({ detail }) => chosen.push([detail.object, detail.fly]));
	const visible = () => element.all('.sv-row').filter(row => !row.hidden);
	return { element, search, state, open, scene, chosen, visible, key: name => element.send('keydown', { key: name }) };
}

test('only the rows that somebody can see are elements', () => {
	const { element, open, visible, state } = createTree(Array.from({ length: 5000 }, (_, i) => i === 1 ? hostile : `Object ${i}`));
	open();
	assert.ok(visible().length < 30, `${visible().length}`);
	assert.ok(visible()[1].textContent.includes(hostile));
	assert.equal(element.all('.sv-space')[0].style.height, `${5000 * 22}px`);
	element.scrollTop = 4000 * 22;
	element.send('scroll');
	assert.ok(visible().some(row => row.textContent.includes('Object 4005')));

	state.select(100);
	assert.ok(element.scrollTop <= 100 * 22 && element.scrollTop + element.clientHeight >= 101 * 22, 'it scrolls to what is selected');
	const row = visible().find(found => found.getAttribute('aria-selected') === 'true');
	assert.equal(row.id, 'sv-row-100');
	assert.equal(element.getAttribute('aria-activedescendant'), row.id);
	assert.deepEqual([row.getAttribute('aria-level'), row.getAttribute('aria-posinset'), row.getAttribute('aria-setsize')], ['2', '100', '4999']);
});

test('the tree works with the keys', () => {
	const { open, chosen, key, visible } = createTree(['Level', 'A', 'B']);
	assert.equal(key('ArrowDown'), false, 'there is no scene yet');
	open();
	['ArrowDown', 'ArrowDown', 'End', 'ArrowLeft', 'ArrowLeft'].forEach(name => assert.equal(key(name), true));
	assert.deepEqual(chosen.map(([object]) => object), [0, 1, 2, 0], 'and the last one closes the top');
	assert.equal(visible().length, 1);
	assert.equal(visible()[0].getAttribute('aria-expanded'), 'false');
	key('ArrowRight');
	assert.equal(visible().length, 3);
	key('ArrowRight');
	key('Enter');
	assert.deepEqual(chosen.slice(-2), [[1, false], [1, true]]);
	assert.equal(key('w'), false, 'that one is for the camera');
});

test('the tree works with the mouse', () => {
	const { open, chosen, visible, state } = createTree(['Level', 'A', 'B']);
	open();
	const click = (element, detail = 1) => element.send('click', { detail });
	click(visible()[1].all('.sv-name')[0]);
	visible()[1].send('dblclick');
	assert.deepEqual(chosen, [[1, false], [1, true]]);
	click(visible()[2].all('.sv-eye')[0]);
	assert.deepEqual([...state.hidden], [0, 0, 1]);
	assert.ok(visible()[2].className.includes('sv-hidden'));
	click(visible()[0].all('.sv-twist')[0]);
	assert.equal(visible().length, 1);
	assert.equal(chosen.length, 2, 'opening and hiding select nothing');
});

test('objects that are off in the game are grey', () => {
	const { open, scene, visible } = createTree(['Level', 'A', 'B']);
	scene.flags[2] = 1;
	open();
	assert.deepEqual(visible().map(row => row.className.includes('sv-off')), [false, false, true]);
});

test('a result of the search is selected and flown to', async () => {
	const { element, open, search, chosen, visible } = createTree(['Level', 'Door', 'Lamp', 'Door']);
	open();
	search.value = 'door';
	search.send('input');
	assert.equal(visible().length, 4, 'not with every letter');
	await new Promise(resolve => { setTimeout(resolve, 120); });
	assert.deepEqual(visible().map(row => row.textContent), ['DoorLevel', 'DoorLevel'], 'with the name of the parent');
	visible()[1].send('click', { detail: 1 });
	search.send('keydown', { key: 'Enter' });
	assert.deepEqual(chosen, [[3, true], [1, true]]);
	search.send('keydown', { key: 'ArrowDown' });
	assert.equal(document.activeElement, element);

	search.value = 'nobody';
	search.send('keydown', { key: 'Enter' });
	assert.deepEqual([visible().length, element.all('.sv-nothing')[0].hidden], [0, false]);
	search.value = '';
	search.send('keydown', { key: 'Enter' });
	assert.deepEqual([visible().length, element.all('.sv-nothing')[0].hidden, chosen.length], [4, true, 3]);
});

test('what is missing is counted by kind', () => {
	const scene = { header: { missing: [{ kind: 'terrain', count: 300, objects: [4, 5] }] } };
	const problems = [{ kind: 'mesh', text: 'cut off', object: 2 }, { kind: 'gone', text: 'gone', object: -1 }, { kind: 'mesh', text: 'empty', object: 3 }];
	assert.deepEqual(collectMissing(scene, problems), [
		{ kind: 'terrain', count: 300, entries: [{ object: 4, text: '' }, { object: 5, text: '' }] },
		{ kind: 'mesh', count: 2, entries: [{ object: 2, text: 'cut off' }, { object: 3, text: 'empty' }] },
	]);
});

test('the text of an object is on top, with its font and what is wrong with it', async () => {
	const said = { value: `${hostile}\n\u202eleft`, why: null, letters: '', font: link('Sans', 'TMP_FontAsset'), size: 36 };
	const { element } = await show(createDetails({ text: said }));
	const parts = element.all('.sv-part');
	assert.ok(parts[0].textContent.startsWith(`text${hostile}\n\u25a1left`), parts[0].textContent);
	assert.ok(parts[0].textContent.includes('fontSans TMP_FontAssetsize36text_note'), parts[0].textContent);
	assert.equal(parts[0].all('img').length, 0);

	const problem = (await show(createDetails({ why: 'text', text: { ...said, why: 'letters', letters: '\u00e9\u20ac', font: null } }))).element;
	assert.ok(problem.textContent.includes('text_letters \u00e9\u20ac'), problem.textContent);
	assert.ok(!problem.textContent.includes('why_'));
	const newer = (await show(createDetails({ text: { ...said, value: '', why: 'newer' } }))).element.textContent;
	assert.ok(newer.includes('text_empty') && newer.includes('newer'), newer);
	assert.ok(!(await show(createDetails({ text: null }))).element.textContent.includes('text_note'));
});

test('a missing text has its reason beside it', () => {
	const scene = { header: { missing: [{ kind: 'text', count: 3, objects: [4, 5], reasons: ['letters', 'newer'] }, { kind: 'terrain', count: 1, objects: [6] }] } };
	assert.deepEqual(collectMissing(scene, [{ kind: 'text', text: 'Too long.', object: 7 }], { text_letters: 'No such letter.' }), [
		{ kind: 'text', count: 4, entries: [{ object: 4, text: 'No such letter.' }, { object: 5, text: 'newer' }, { object: 7, text: 'Too long.' }] },
		{ kind: 'terrain', count: 1, entries: [{ object: 6, text: '' }] },
	]);
});

test('the status line has the numbers, and the missing things lead to their object', async () => {
	const element = new FakeElement('footer');
	const { state, open, scene } = createState();
	scene.header.missing = [{ kind: 'terrain', count: 1, objects: [2] }];
	new StatusLine(element, state);
	open();
	state.setStats({ drawn: 7, calls: 3, triangles: 12345, meshes: [2, 5] });
	state.addProblem({ kind: 'mesh', text: hostile, object: 1 });
	await new Promise(resolve => { setTimeout(resolve, 300); });
	assert.equal(element.textContent, '3 objects7 drawn 3 12k2 of 52 missing');
	state.setStats({ ...state.stats, meshes: [5, 5], textures: [3, 4] });
	await new Promise(resolve => { setTimeout(resolve, 300); });
	assert.equal(element.textContent, '3 objects7 drawn 3 12k3 of 4 textures2 missing');

	element.openAll();
	assert.ok(element.textContent.includes(`missing_mesh (1)${hostile} ${hostile}`), element.textContent);
	let flown = null;
	state.addEventListener('select', ({ detail }) => { flown = detail; });
	element.button('Fence').click();
	assert.deepEqual(flown, { object: 2, fly: true });
});

test('a problem of the whole picture is a message with a way out', () => {
	const element = new FakeElement('div');
	const { state, open } = createState();
	let rest = 0;
	const message = new Message(element, state, () => { rest++; });
	open();
	state.addProblem({ kind: 'mesh', text: 'only one mesh' });
	assert.equal(element.textContent, '');
	state.addProblem({ kind: 'gone', text: '' });
	assert.equal(element.textContent, 'gonereloadto_list');
	state.addProblem({ kind: 'limit', text: '5 of 9' });
	assert.equal(element.textContent, '5 of 9load_rest');
	element.button('load_rest').click();
	assert.deepEqual([element.textContent, rest], ['', 1]);
	message.show('Not here.', ['close']);
	element.button('close').click();
	assert.equal(element.textContent, '');
});

test('texts keep what is put into them', () => {
	assert.equal(format('{0} and {1} and {2}', '$&', '{0}'), '$& and {0} and {2}');
});

test('the filter of the list looks at the names', () => {
	const list = ['Level 1', 'Menu', 'level 2'].map(name => ({ cells: [{ textContent: name }, { textContent: '1' }], hidden: false }));
	filterRows(list, ' LEVEL ');
	assert.deepEqual(list.map(row => row.hidden), [false, true, false]);
	filterRows(list, '');
	assert.deepEqual(list.map(row => row.hidden), [false, false, false]);
});
