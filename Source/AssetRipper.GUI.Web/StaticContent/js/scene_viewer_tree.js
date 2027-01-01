// The objects of the scene as a tree, and the search. Only the rows that somebody can see are elements.

import { create } from './scene_viewer_dom.js';
import { displayName } from './scene_viewer_state.js';

/** The height of a row in pixels, like in the style sheet. */
const rowHeight = 22;
/** Rows above and below the visible ones, so that nothing is empty while it scrolls. */
const spareRows = 6;
const searchDelay = 80;
/** How long the search gets ready before it lets the page do something else, in milliseconds. */
const slice = 6;

/** Bits of scene.flags. */
const onWithParents = 2;

/** Which rows there are. It knows nothing about the page. */
export class TreeModel {
	/** The objects in the order of the rows. Only the first `count` numbers mean something. */
	rows;
	count = 0;
	/** Whether the rows are the results of a search. */
	isSearch = false;

	#scene;
	#open;
	/** The first child of each object, and at the end the first object without a parent. -1 = none. */
	#firstChild;
	/** How many children each object has, and at the end how many have no parent. */
	#childCounts;
	#next;
	/** The place of each object among those with the same parent, from 1. */
	#positions;
	#depths;
	/** Names in lower case, and the objects with each class. Both are complete up to #prepared. */
	#names = [];
	#classes = new Map();
	#prepared = 0;

	constructor(scene) {
		const { count, parents } = scene;
		this.#scene = scene;
		this.#open = new Uint8Array(count);
		this.#firstChild = new Int32Array(count + 1).fill(-1);
		this.#childCounts = new Int32Array(count + 1);
		this.#next = new Int32Array(count);
		this.#positions = new Int32Array(count);
		this.#depths = new Uint16Array(count);
		this.rows = new Int32Array(count);
		for (let i = count - 1; i >= 0; i--) {
			const parent = parents[i] < 0 ? count : parents[i];
			this.#next[i] = this.#firstChild[parent];
			this.#firstChild[parent] = i;
		}
		for (let i = 0; i < count; i++) {
			this.#depths[i] = parents[i] < 0 ? 0 : Math.min(this.#depths[parents[i]] + 1, 0xffff);
			this.#positions[i] = ++this.#childCounts[parents[i] < 0 ? count : parents[i]];
		}
		const root = this.#firstChild[count];
		if (count > 0 && this.#next[root] < 0) {
			this.#open[root] = 1;
		}
		this.#build();
	}

	hasChildren(object) {
		return this.#firstChild[object] >= 0;
	}

	isOpen(object) {
		return this.#open[object] === 1;
	}

	depth(object) {
		return this.#depths[object];
	}

	/** The place among the objects with the same parent, from 1, and how many they are. */
	place(object) {
		const { count, parents } = this.#scene;
		return { position: this.#positions[object], size: this.#childCounts[parents[object] < 0 ? count : parents[object]] };
	}

	/** The row of an object, or -1. */
	rowOf(object) {
		return this.rows.subarray(0, this.count).indexOf(object);
	}

	setOpen(object, isOpen) {
		if (this.hasChildren(object) && this.isOpen(object) !== isOpen) {
			this.#open[object] = isOpen ? 1 : 0;
			if (!this.isSearch) {
				this.#build();
			}
		}
	}

	/** Opens everything above an object, so that it has a row when nobody searches. */
	reveal(object) {
		const { parents } = this.#scene;
		let changed = false;
		for (let i = parents[object]; i >= 0; i = parents[i]) {
			changed ||= this.#open[i] === 0;
			this.#open[i] = 1;
		}
		if (changed && !this.isSearch) {
			this.#build();
		}
	}

	/**
	 * Shows what has the text in its name, or everything without a text.
	 * "t:Door lamp" finds what has a class with "door" in its name and "lamp" in its own.
	 */
	search(text) {
		const [, type, rest] = /^t:(\S*)\s*(.*)$/i.exec(text.trim()) ?? [null, '', text.trim()];
		const [className, name] = [type.toLowerCase(), rest.toLowerCase()];
		this.isSearch = className !== '' || name !== '';
		if (!this.isSearch) {
			this.#build();
			return;
		}

		this.prepare(Infinity);
		let withClass = null;
		if (className !== '') {
			withClass = new Uint8Array(this.#scene.count);
			for (const [key, objects] of this.#classes) {
				if (key.toLowerCase().includes(className)) {
					objects.forEach(object => { withClass[object] = 1; });
				}
			}
		}
		this.count = 0;
		for (let i = 0; i < this.#scene.count; i++) {
			if ((withClass === null || withClass[i] === 1) && this.#names[i].includes(name)) {
				this.rows[this.count++] = i;
			}
		}
	}

	/** Reads names and classes for the search until a time of performance.now(). Returns whether everything is ready. */
	prepare(until) {
		const { count, name, classesOf } = this.#scene;
		while (this.#prepared < count) {
			// Asking for the time takes longer than an object.
			const end = Math.min(count, this.#prepared + 256);
			for (let i = this.#prepared; i < end; i++) {
				this.#names.push(name(i).toLowerCase());
				for (const type of classesOf(i)) {
					const objects = this.#classes.get(type);
					if (objects === undefined) {
						this.#classes.set(type, [i]);
					} else {
						objects.push(i);
					}
				}
			}
			this.#prepared = end;
			if (performance.now() > until) {
				break;
			}
		}
		return this.#prepared === count;
	}

	#build() {
		const { count, parents } = this.#scene;
		this.count = 0;
		let i = this.#firstChild[count];
		while (i >= 0) {
			this.rows[this.count++] = i;
			if (this.#open[i] === 1 && this.#firstChild[i] >= 0) {
				i = this.#firstChild[i];
				continue;
			}
			while (i >= 0 && this.#next[i] < 0) {
				i = parents[i];
			}
			i = i < 0 ? -1 : this.#next[i];
		}
	}
}

/** The elements for a TreeModel. Rows are used again for other objects, so a click never loses its element. */
export class Tree {
	#element;
	#searchInput;
	#state;
	#model = null;
	#space = create('div', { className: 'sv-space', role: 'none' });
	#list = create('div', { className: 'sv-rows', role: 'none' });
	#nothing = create('div', { className: 'sv-nothing', role: 'none', hidden: true });
	#rows = [];
	#searchTimer = 0;

	constructor(element, searchInput, state) {
		this.#element = element;
		this.#searchInput = searchInput;
		this.#state = state;
		this.#nothing.textContent = state.texts.no_results;
		element.replaceChildren(this.#space, this.#list, this.#nothing);

		element.addEventListener('scroll', () => this.#render());
		element.addEventListener('click', event => this.#click(event));
		element.addEventListener('dblclick', event => this.#doubleClick(event));
		element.addEventListener('keydown', event => this.#keyDown(event));
		searchInput.addEventListener('input', () => {
			clearTimeout(this.#searchTimer);
			this.#searchTimer = setTimeout(() => this.#search(), searchDelay);
		});
		searchInput.addEventListener('keydown', event => this.#searchKeyDown(event));
		if (globalThis.ResizeObserver !== undefined) {
			new ResizeObserver(() => this.#render()).observe(element);
		}

		state.addEventListener('scene', () => this.#setScene());
		state.addEventListener('select', ({ detail: { object } }) => this.#show(object));
		state.addEventListener('hidden', () => this.#render());
	}

	#setScene() {
		this.#model = new TreeModel(this.#state.scene);
		this.#element.scrollTop = 0;
		this.#search();
		const model = this.#model;
		const prepare = () => {
			if (model === this.#model && !model.prepare(performance.now() + slice)) {
				setTimeout(prepare);
			}
		};
		setTimeout(prepare);
	}

	#search() {
		clearTimeout(this.#searchTimer);
		if (this.#model === null) {
			return;
		}
		const wasSearch = this.#model.isSearch;
		this.#model.search(this.#searchInput.value);
		if (this.#model.isSearch) {
			this.#element.scrollTop = 0;
			this.#render();
		} else if (wasSearch && this.#state.selected >= 0) {
			this.#show(this.#state.selected);
		} else {
			this.#render();
		}
	}

	/** Makes an object visible in the tree. A search stays as it is. */
	#show(object) {
		if (this.#model === null) {
			return;
		}
		if (object >= 0) {
			this.#model.reveal(object);
			const row = this.#model.rowOf(object);
			const { scrollTop, clientHeight } = this.#element;
			const top = row * rowHeight;
			if (row >= 0 && (top < scrollTop || top + rowHeight > scrollTop + clientHeight)) {
				// The next row while somebody walks through the tree with the keys, else the middle.
				const isNear = top >= scrollTop - 2 * rowHeight && top <= scrollTop + clientHeight + rowHeight;
				this.#setHeight();
				this.#element.scrollTop = !isNear ? top - (clientHeight - rowHeight) / 2 : top < scrollTop ? top : top + rowHeight - clientHeight;
			}
		}
		this.#render();
	}

	#setHeight() {
		this.#space.style.height = `${this.#model.count * rowHeight}px`;
	}

	#render() {
		if (this.#model === null) {
			return;
		}
		const { count, rows } = this.#model;
		this.#setHeight();
		const { scrollTop, clientHeight } = this.#element;
		const first = Math.max(0, Math.min(Math.floor(scrollTop / rowHeight), count) - spareRows);
		const shown = Math.min(count - first, Math.ceil(clientHeight / rowHeight) + 2 * spareRows);
		while (this.#rows.length < shown) {
			const row = this.#createRow();
			this.#rows.push(row);
			this.#list.append(row.element);
		}
		this.#list.style.transform = `translateY(${first * rowHeight}px)`;
		let active = '';
		this.#rows.forEach((row, k) => {
			row.element.hidden = k >= shown;
			if (k < shown) {
				this.#fillRow(row, rows[first + k], first + k);
				if (row.object === this.#state.selected) {
					active = row.element.id;
				}
			}
		});
		if (active === '') {
			this.#element.removeAttribute('aria-activedescendant');
		} else {
			this.#element.setAttribute('aria-activedescendant', active);
		}
		this.#nothing.hidden = count > 0 || !this.#model.isSearch;
	}

	#createRow() {
		const twist = create('span', { className: 'sv-twist', 'aria-hidden': 'true' });
		const name = create('span', { className: 'sv-name' });
		const parent = create('span', { className: 'sv-parent' });
		// Only for the mouse, the key for it is H.
		const eye = create('button', { className: 'sv-eye', type: 'button', tabIndex: -1, 'aria-hidden': 'true' });
		return { object: -1, twist, name, parent, eye, element: create('div', { className: 'sv-row', role: 'treeitem' }, twist, name, parent, eye) };
	}

	#fillRow(row, object, index) {
		const { scene, selected, hidden, texts } = this.#state;
		const model = this.#model;
		const { element } = row;
		const isTree = !model.isSearch;
		const isParent = isTree && model.hasChildren(object);
		row.object = object;
		element.id = `sv-row-${object}`;
		row.name.textContent = element.title = displayName(scene.name(object));
		row.twist.textContent = !isParent ? '' : model.isOpen(object) ? '\u25be' : '\u25b8';
		row.parent.textContent = isTree || scene.parents[object] < 0 ? '' : displayName(scene.name(scene.parents[object]));
		row.eye.title = hidden[object] === 1 ? texts.unhide : texts.hide;
		element.style.setProperty('--depth', isTree ? model.depth(object) : 0);
		element.classList.toggle('sv-off', (scene.flags[object] & onWithParents) === 0);
		element.classList.toggle('sv-hidden', hidden[object] === 1);
		const { position, size } = isTree ? model.place(object) : { position: index + 1, size: model.count };
		element.setAttribute('aria-level', isTree ? model.depth(object) + 1 : 1);
		element.setAttribute('aria-posinset', position);
		element.setAttribute('aria-setsize', size);
		element.setAttribute('aria-selected', object === selected);
		if (isParent) {
			element.setAttribute('aria-expanded', model.isOpen(object));
		} else {
			element.removeAttribute('aria-expanded');
		}
	}

	#rowAt(event) {
		const element = event.target.closest('.sv-row');
		return element === null ? undefined : this.#rows.find(row => row.element === element);
	}

	#click(event) {
		const row = this.#rowAt(event);
		if (row === undefined) {
			return;
		}
		if (event.target === row.eye) {
			this.#state.toggleHidden(row.object);
		} else if (event.target === row.twist && row.twist.textContent !== '') {
			this.#toggle(row.object);
		} else if (event.detail < 2) {
			this.#choose(row.object, this.#model.isSearch);
		}
	}

	#doubleClick(event) {
		const row = this.#rowAt(event);
		if (row !== undefined && event.target !== row.eye && event.target !== row.twist) {
			this.#choose(row.object, true);
		}
	}

	#toggle(object, isOpen = !this.#model.isOpen(object)) {
		this.#model.setOpen(object, isOpen);
		this.#render();
	}

	#choose(object, fly) {
		this.#state.select(object, { fly });
	}

	#keyDown(event) {
		const model = this.#model;
		if (model === null || model.count === 0 || event.ctrlKey || event.altKey || event.metaKey) {
			return;
		}
		const { selected, scene } = this.#state;
		const row = selected < 0 ? -1 : model.rowOf(selected);
		const page = Math.max(1, Math.floor(this.#element.clientHeight / rowHeight) - 1);
		const go = index => this.#choose(model.rows[Math.min(model.count - 1, Math.max(0, index))], false);
		const isParent = row >= 0 && !model.isSearch && model.hasChildren(selected);
		switch (event.key) {
			case 'ArrowDown': go(row + 1); break;
			case 'ArrowUp': go(row < 0 ? 0 : row - 1); break;
			case 'PageDown': go(row + page); break;
			case 'PageUp': go(row - page); break;
			case 'Home': go(0); break;
			case 'End': go(model.count - 1); break;
			case 'ArrowRight':
				if (isParent && !model.isOpen(selected)) {
					this.#toggle(selected, true);
				} else if (isParent) {
					go(row + 1);
				}
				break;
			case 'ArrowLeft':
				if (isParent && model.isOpen(selected)) {
					this.#toggle(selected, false);
				} else if (row >= 0 && !model.isSearch && scene.parents[selected] >= 0) {
					this.#choose(scene.parents[selected], false);
				}
				break;
			case 'Enter':
				if (row >= 0) {
					this.#choose(selected, true);
				}
				break;
			default: return;
		}
		event.preventDefault();
	}

	#searchKeyDown(event) {
		if (event.key !== 'Enter' && event.key !== 'ArrowDown') {
			return;
		}
		event.preventDefault();
		this.#search();
		if (this.#model !== null && this.#model.count > 0 && this.#model.isSearch) {
			this.#choose(this.#model.rows[0], event.key === 'Enter');
		}
		if (event.key === 'ArrowDown') {
			this.#element.focus();
		}
	}
}
