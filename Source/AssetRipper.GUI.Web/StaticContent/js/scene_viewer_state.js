// What the parts of the scene viewer share: the scene, the selected object, the options, and the news about them.
// Nobody changes the fields from outside. The functions do it and tell everybody with an event.

let unnamed = '';

/** Characters without a picture that are right inside of a word in some languages, but no name on their own. */
const invisible = /[\u00ad\u034f\u115f\u1160\u17b4\u17b5\u180b-\u180e\u200b-\u200d\u2060-\u2065\u206a-\u206f\u2800\u3164\ufe00-\ufe0f\ufeff\uffa0]/g;

/**
 * Makes a name from the game safe to read: control characters and the ones that turn the direction of text become a box,
 * and a name without anything to see becomes "(no name)". Show it with textContent, never as HTML.
 */
export function displayName(text) {
	const visible = text.replace(/[\u0000-\u001f\u007f-\u009f\u061c\u200e\u200f\u2028-\u202e\u2066-\u2069]/g, '\u25a1');
	return visible.replace(invisible, '').trim() === '' ? unnamed : visible;
}

export class ViewerState extends EventTarget {
	scene = null;
	selected = -1;
	/** One byte for each object, 1 = hidden by hand, also for everything below. */
	hidden = new Uint8Array(0);
	problems = [];
	stats = {};
	options = { mode: '3d', light: 'bright', fog: false, vertexColors: false, textureBudget: 512 };

	/** Takes the data attributes of the page: query, select and texts, which is JSON. */
	constructor({ query = '', select = '', texts = '{}' } = {}) {
		super();
		this.query = query;
		/** The path of the asset that the page was opened for, or an empty string. */
		this.requested = select;
		this.texts = JSON.parse(texts);
		unnamed = this.texts.unnamed ?? '';
	}

	/** The address of an answer for this scene. Parameters are encoded here. */
	url(name, parameters = {}) {
		const token = this.scene === null ? {} : { Token: this.scene.header.token };
		return `/SceneViewer/${name}?${this.query}&${new URLSearchParams({ ...token, ...parameters })}`.replace(/&$/, '');
	}

	/** A new scene. Nothing is selected or hidden in it, and it has no problems yet. */
	setScene(scene) {
		this.scene = scene;
		this.selected = -1;
		this.hidden = new Uint8Array(scene.count);
		this.problems = [];
		this.stats = {};
		this.#tell('scene');
	}

	/** Selects an object, or nothing with -1. The event also comes when it is selected already, because fly can be new. */
	select(object, { fly = false } = {}) {
		this.selected = object;
		this.#tell('select', { object, fly });
	}

	/** Hides or shows an object and everything below it. */
	toggleHidden(object) {
		const value = this.hidden[object] === 1 ? 0 : 1;
		const { count, parents } = this.scene;
		const inside = new Uint8Array(count);
		inside[object] = 1;
		this.hidden[object] = value;
		for (let i = object + 1; i < count; i++) {
			if (parents[i] >= 0 && inside[parents[i]] === 1) {
				inside[i] = 1;
				this.hidden[i] = value;
			}
		}
		this.#tell('hidden');
	}

	showAll() {
		this.hidden.fill(0);
		this.#tell('hidden');
	}

	setOption(name, value) {
		this.options[name] = value;
		this.#tell('option', { name, value });
	}

	/** Something that is missing in the picture. object is -1 when no single object is meant. */
	addProblem({ kind, text, object = -1 }) {
		const problem = { kind, text, object };
		this.problems.push(problem);
		this.#tell('problem', problem);
	}

	setStats(stats) {
		this.stats = stats;
		this.#tell('stats', stats);
	}

	#tell(type, detail = null) {
		this.dispatchEvent(new CustomEvent(type, { detail }));
	}
}
