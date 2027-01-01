import assert from 'node:assert/strict';
import { test } from 'node:test';
import { LightChoice, canShowGameLight, firstLight, isTooDark, readChoice, saveChoice } from './scene_viewer_light_choice.js';

const lamp = { type: 'point', color: [1, 0.9, 0.8], intensity: 2 };
const header = values => ({ pipeline: 'urp', lightmaps: [], lights: [], ...values });

test('a scene with light maps or lamps starts with the light of the game', () => {
	assert.equal(firstLight(header({ lightmaps: [-1, 4] }), null), 'game');
	assert.equal(firstLight(header({ lights: [lamp] }), null), 'game');
});

test('a scene without light starts bright', () => {
	assert.equal(firstLight(header(), null), 'bright');
	assert.equal(firstLight(header({ lightmaps: [-1] }), null), 'bright', 'the texture of the light map is not in the game');
	assert.equal(firstLight(header({ lights: [{ ...lamp, intensity: 0 }, { ...lamp, color: [0, 0, 0] }] }), null), 'bright', 'the lamps give no light');
});

test('the light of a pipeline that is not known well enough is never shown', () => {
	const scene = header({ pipeline: 'hdrp', lights: [lamp] });
	assert.equal(canShowGameLight(scene), false);
	assert.equal(firstLight(scene, null), 'bright');
	assert.equal(firstLight(scene, 'game'), 'bright');
	assert.equal(firstLight(scene, 'colors'), 'colors');
});

test('what somebody chose stays for the next scenes', () => {
	const saved = new Map();
	const storage = () => ({ getItem: key => saved.get(key) ?? null, setItem: (key, value) => saved.set(key, value) });
	assert.equal(readChoice(storage), null);

	saveChoice('colors', storage);

	assert.equal(firstLight(header({ lights: [lamp] }), readChoice(storage)), 'colors');
	saveChoice('game', storage);
	assert.equal(firstLight(header(), readChoice(storage)), 'game');
});

test('something else in the storage is no choice', () => {
	assert.equal(readChoice(() => ({ getItem: () => 'purple' })), null);
});

test('a browser that forbids the storage only forgets the choice', () => {
	const forbid = () => {
		throw new Error('forbidden');
	};
	for (const storage of [forbid, () => ({ getItem: forbid, setItem: forbid }), () => undefined]) {
		saveChoice('game', storage);
		assert.equal(readChoice(storage), null);
	}
});

test('a picture is too dark when most of what there is to see is black in the light of the game', () => {
	const bright = [NaN, 0.5, 0.5, 0.5, 0.5, 0.01];
	assert.equal(isTooDark([NaN, 0.01, 0.01, 0.01, 0.01, 0.01], bright), true);
	assert.equal(isTooDark([NaN, 0.01, 0.01, 0.3, 0.3, 0.01], bright), false, 'half of it can be seen');
	assert.equal(isTooDark([NaN, NaN], [NaN, NaN]), false, 'there is nothing in the picture');
	assert.equal(isTooDark([0.01], [0.01]), false, 'the object itself is black');
	assert.equal(isTooDark([], []), false, 'the graphics card is lost');
});

const lit = header({ lights: [lamp] });
const loaded = { meshes: [3, 3], textures: [2, 2] };
const loading = { meshes: [3, 3], textures: [1, 2] };

/** A page whose picture is as bright as `picture` says for each kind of light. */
function createPage(saved = new Map()) {
	const page = { light: null, measured: [], picture: { bright: [0.5, 0.5], game: [0.01, 0.01] } };
	const choice = new LightChoice(light => { page.light = light; }, () => ({ getItem: key => saved.get(key) ?? null, setItem: (key, value) => saved.set(key, value) }));
	const look = (times, progress = loaded) => {
		for (let i = 0; i < times; i++) {
			choice.look(progress, light => {
				page.measured.push(light);
				return page.picture[light];
			});
		}
	};
	return { page, choice, look, saved };
}

test('a scene without anything to see in its own light becomes bright', () => {
	const { page, choice, look, saved } = createPage();
	choice.open(lit);
	assert.equal(page.light, 'game');

	look(20);

	assert.equal(page.light, 'bright');
	assert.deepEqual(page.measured, ['bright', 'game'], 'the picture is only measured once');
	assert.equal(saved.size, 0, 'nobody chose this, so the next scene starts with its own light');
	choice.open(lit);
	assert.equal(page.light, 'game');
	look(20);
	assert.equal(page.light, 'bright', 'the next scene is measured too');
});

test('a scene that can be seen keeps its own light', () => {
	const { page, choice, look } = createPage();
	page.picture.game = [0.01, 0.3];
	choice.open(lit);

	look(20);

	assert.deepEqual([page.light, page.measured.length], ['game', 2]);
});

test('the picture is only measured when everything was there for some time', () => {
	const { page, choice, look } = createPage();
	choice.open(lit);

	look(20, { meshes: [0, 3], textures: [0, 0] });
	look(4);
	look(20, loading);
	look(4);
	assert.deepEqual(page.measured, []);
	look(1);
	assert.equal(page.measured.length, 2);
});

test('a light that somebody chose stays, however dark it is', () => {
	const { page, choice, look, saved } = createPage();
	choice.open(lit);
	choice.choose('game');
	look(20);
	assert.deepEqual([page.light, page.measured], ['game', []]);

	const next = createPage(saved);
	next.choice.open(header());
	next.look(20);
	assert.deepEqual([next.page.light, next.page.measured], ['game', []]);
});

test('a scene that starts bright is not measured', () => {
	const { page, choice, look } = createPage();
	choice.open(header());
	look(20);
	assert.deepEqual([page.light, page.measured], ['bright', []]);
});
