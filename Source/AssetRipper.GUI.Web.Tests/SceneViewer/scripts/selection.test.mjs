import assert from 'node:assert/strict';
import { test } from 'node:test';
import { findBelow, findExtras, isEmpty } from './scene_viewer_selection.js';

/** One group for each part of a tree: 0 is off and has 1, a tree with the versions 2 to 4, and 5, a lamp with its shadow 6. */
const scene = {
	count: 7, parents: Int32Array.of(-1, 0, 1, 1, 1, 0, 5), instances: Int32Array.from([2, 3, 4, 5, 6].flatMap(object => [object, object])), instanceFlags: Uint8Array.of(0, 1, 1, 0, 2),
	groups: [0, 1, 2, 3, 4].map(first => ({ first, count: 1, shown: 0 })),
};
const extras = object => findExtras(scene, object, findBelow(scene, object)).map(([, i]) => scene.instances[2 * i]);

test('something that is off looks as if it was on: only the best version, and no shadow', () => {
	assert.deepEqual(extras(0), [2, 5]);
	assert.deepEqual(extras(1), [2]);
	assert.deepEqual(extras(5), [5]);
});

test('a worse version or a shadow that is selected itself is there', () => {
	assert.deepEqual(extras(3), [3]);
	assert.deepEqual(extras(6), [6]);
});

test('a scene is empty when the game shows nothing in it that can be drawn', () => {
	assert.equal(isEmpty({ groups: [] }), true);
	assert.equal(isEmpty(scene), true);
	assert.equal(isEmpty({ groups: [{ shown: 0 }, { shown: 1 }] }), false);
});
