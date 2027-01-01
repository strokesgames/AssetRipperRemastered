import assert from 'node:assert/strict';
import { test } from 'node:test';
import { ViewerState, displayName } from './scene_viewer_state.js';

/** 0 > 1 > 2, 0 > 3, 4 */
const scene = { count: 5, parents: Int32Array.of(-1, 0, 1, 0, -1), header: { token: 'abc' } };

function create() {
	const state = new ViewerState({ query: 'Path=%7B%7D', select: '{"D":1}', texts: '{"unnamed":"(no name)"}' });
	const events = [];
	for (const type of ['scene', 'select', 'hidden', 'option', 'problem', 'stats']) {
		state.addEventListener(type, event => events.push([type, event.detail]));
	}
	return { state, events };
}

test('addresses have the scene, then the token and the encoded parameters', () => {
	const { state } = create();
	assert.equal(state.url('Scene.bin'), '/SceneViewer/Scene.bin?Path=%7B%7D');
	state.setScene(scene);
	assert.equal(state.url('Object.json', { Index: 4 }), '/SceneViewer/Object.json?Path=%7B%7D&Token=abc&Index=4');
	assert.equal(state.url('Object.json', { Asset: '{"D":1}&x' }), '/SceneViewer/Object.json?Path=%7B%7D&Token=abc&Asset=%7B%22D%22%3A1%7D%26x');
	assert.equal(state.requested, '{"D":1}');
});

test('a new scene starts from nothing', () => {
	const { state, events } = create();
	state.setScene(scene);
	state.select(3);
	state.toggleHidden(1);
	state.addProblem({ kind: 'mesh', text: 'broken' });

	state.setScene(scene);

	assert.deepEqual([state.selected, [...state.hidden], state.problems], [-1, [0, 0, 0, 0, 0], []]);
	assert.deepEqual(events.map(([type]) => type), ['scene', 'select', 'hidden', 'problem', 'scene']);
});

test('hiding an object hides everything below it', () => {
	const { state } = create();
	state.setScene(scene);

	state.toggleHidden(1);
	assert.deepEqual([...state.hidden], [0, 1, 1, 0, 0]);
	state.toggleHidden(0);
	assert.deepEqual([...state.hidden], [1, 1, 1, 1, 0]);
	state.toggleHidden(1);
	assert.deepEqual([...state.hidden], [1, 0, 0, 1, 0]);
	state.showAll();
	assert.deepEqual([...state.hidden], [0, 0, 0, 0, 0]);
});

test('events say what changed', () => {
	const { state, events } = create();
	state.setScene(scene);
	state.select(2, { fly: true });
	state.select(-1);
	state.setOption('light', 'game');
	state.addProblem({ kind: 'texture', text: 'no data', object: 4 });
	state.setStats({ drawn: 3 });

	assert.deepEqual(events.slice(1), [
		['select', { object: 2, fly: true }],
		['select', { object: -1, fly: false }],
		['option', { name: 'light', value: 'game' }],
		['problem', { kind: 'texture', text: 'no data', object: 4 }],
		['stats', { drawn: 3 }],
	]);
	assert.equal(state.options.light, 'game');
	assert.deepEqual(state.stats, { drawn: 3 });
});

test('names are safe to read', () => {
	create();
	assert.equal(displayName('Chairs (13)'), 'Chairs (13)');
	assert.equal(displayName('<img src=x onerror=alert(1)>'), '<img src=x onerror=alert(1)>');
	assert.equal(displayName('a\u0000b\nc\u0085d'), 'a\u25a1b\u25a1c\u25a1d');
	assert.equal(displayName('exe\u202egnp'), 'exe\u25a1gnp');
	assert.equal(displayName(''), '(no name)');
	assert.equal(displayName('  \u3000'), '(no name)');
	for (const nothing of ['\u200b\u200b\u200b', '\u3164', '\u00ad', '\ufeff \u2060', '\u115f\u1160', '\u2800']) {
		assert.equal(displayName(nothing), '(no name)', nothing.charCodeAt(0).toString(16));
	}
	assert.equal(displayName('a\u200fb\u061cc\u200ed'), 'a\u25a1b\u25a1c\u25a1d', 'they turn the direction of what follows');
	assert.equal(displayName('\u0645\u06cc\u200c\u062e\u0648\u0627\u0647\u0645'), '\u0645\u06cc\u200c\u062e\u0648\u0627\u0647\u0645', 'a word of a language that needs them stays as it is');
});
