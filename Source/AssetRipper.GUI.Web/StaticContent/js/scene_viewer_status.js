// The line at the bottom, the list of what is missing in the picture, and the sentences over the picture.

import { button, create, displayText, foldable, format } from './scene_viewer_dom.js';
import { displayName } from './scene_viewer_state.js';

/** Changes of the numbers are shown this often, in milliseconds. */
const interval = 250;
/** The description has at most as many objects of each kind too. */
const maxEntries = 200;

/** Problems that are about the whole picture and not about one thing in it, and what somebody can do. */
const messageButtons = { gone: ['reload', 'to_list'], offline: ['reload'], context_lost: ['reload'], limit: ['load_rest'] };

/**
 * Collects what is missing: { kind, count, entries: [{ object, text }] }, from the description and from the problems while loading.
 * texts has a sentence for each reason of a text.
 */
export function collectMissing(scene, problems, texts = {}) {
	const kinds = new Map();
	for (const { kind, count, objects, reasons = [] } of scene.header.missing) {
		kinds.set(kind, { kind, count, entries: objects.map((object, i) => ({ object, text: texts[`text_${reasons[i]}`] ?? reasons[i] ?? '' })) });
	}
	for (const { kind, text, object } of problems) {
		if (kind in messageButtons) {
			continue;
		}
		const found = kinds.get(kind) ?? { kind, count: 0, entries: [] };
		found.count++;
		if (found.entries.length < maxEntries) {
			found.entries.push({ object, text });
		}
		kinds.set(kind, found);
	}
	return [...kinds.values()];
}

export class StatusLine {
	#state;
	#objects = create('span', {});
	#drawn = create('span', {});
	#loading = create('span', {});
	#speed = create('span', {});
	#missingCount = create('summary', {});
	#missingList = create('div', {});
	#missing;
	#timer = 0;

	constructor(element, state) {
		this.#state = state;
		this.#missing = create('details', { className: 'sv-missing', hidden: true }, this.#missingCount, this.#missingList);
		this.#missing.addEventListener('toggle', () => this.#fillMissing());
		this.#missing.addEventListener('keydown', event => {
			if (event.key === 'Escape') {
				this.#missing.open = false;
				this.#missingCount.focus();
			}
		});
		element.replaceChildren(this.#objects, this.#drawn, this.#loading, this.#speed, this.#missing);
		for (const type of ['scene', 'stats', 'problem', 'option']) {
			state.addEventListener(type, () => this.#update());
		}
	}

	/** Shows everything a little later, together with what else happens until then. */
	#update() {
		if (this.#timer === 0) {
			this.#timer = setTimeout(() => {
				this.#timer = 0;
				this.#show();
			}, interval);
		}
	}

	#show() {
		const { scene, stats, texts, options, problems } = this.#state;
		if (scene === null) {
			return;
		}
		this.#objects.textContent = format(texts.status, scene.count);
		this.#drawn.textContent = stats.drawn === undefined ? '' : format(texts.status_drawn, stats.drawn, stats.calls, Math.round(stats.triangles / 1000));
		const isLoading = ([done, all] = [0, 0]) => done < all;
		const textures = [0, 1].map(i => (stats.textures?.[i] ?? 0) + (stats.letters?.[i] ?? 0));
		this.#loading.textContent = isLoading(stats.meshes) ? format(texts.status_loading, ...stats.meshes)
			: isLoading(textures) ? format(texts.status_textures, ...textures) : '';
		const { speed = 1, mode } = options;
		this.#speed.textContent = speed === 1 || mode === '2d' ? '' : `\u00d7 ${Number(speed.toPrecision(2))}`;
		const count = collectMissing(scene, problems).reduce((sum, kind) => sum + kind.count, 0);
		const text = format(texts.missing, count);
		this.#missing.hidden = count === 0;
		if (this.#missingCount.textContent !== text) {
			this.#missingCount.textContent = text;
			this.#fillMissing();
		}
	}

	#fillMissing() {
		if (!this.#missing.open) {
			return;
		}
		const { scene, texts, problems } = this.#state;
		this.#missingList.replaceChildren(...collectMissing(scene, problems, texts).map(({ kind, count, entries }) => {
			const title = `${texts[`missing_${kind}`] ?? kind} (${count.toLocaleString()})`;
			return foldable(create('summary', {}, title), () => entries.map(({ object, text }) => create('div', {},
				object < 0 ? null : button(displayName(scene.name(object)), () => this.#state.select(object, { fly: true }), 'btn btn-link'),
				text === '' ? null : create('span', { className: 'sv-quiet' }, ` ${displayText(text)}`))));
		}));
	}
}

/** One sentence over the picture, with buttons for what can be done. The newest one wins. */
export class Message {
	#element;
	#state;
	#actions;

	/** loadRest is called when somebody wants all parts of a scene that is too large. */
	constructor(element, state, loadRest) {
		this.#element = element;
		this.#state = state;
		this.#actions = {
			close: () => this.show(''),
			reload: () => location.reload(),
			to_list: () => { location.href = document.getElementById('sv-back').href; },
			load_rest: () => {
				this.show('');
				loadRest();
			},
		};
		state.addEventListener('problem', ({ detail: { kind, text } }) => {
			if (kind in messageButtons) {
				this.show(text || state.texts[kind], messageButtons[kind]);
			}
		});
	}

	/** Shows a sentence, or nothing with an empty one. The buttons are names of texts. */
	show(text, buttons = []) {
		this.#element.replaceChildren(...text === '' ? [] : [
			create('p', {}, displayText(text)),
			...buttons.map(name => button(this.#state.texts[name], this.#actions[name])),
		]);
	}

	/** Something is on its way, and nobody knows how long it takes. */
	showWaiting() {
		this.#element.replaceChildren(create('span', { className: 'spinner-border', 'aria-hidden': 'true' }));
	}
}
