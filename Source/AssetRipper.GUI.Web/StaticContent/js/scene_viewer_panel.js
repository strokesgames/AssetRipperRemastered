// The details of the selected object: where it is, what it is made of, its fields, and saving it as a file.

import { button, create, displayText, foldable, format, pageLink } from './scene_viewer_dom.js';
import { canDraw } from './scene_viewer_selection.js';
import { displayName } from './scene_viewer_state.js';

/** An answer that comes faster than this does not make the panel flicker, in milliseconds. */
const waitDelay = 150;
/** Texts that are longer than this are not drawn either. */
const longestText = 20000;
/** The most parents in the line above, the nearest ones. */
const maxAncestors = 12;

/**
 * What is worth seeing of the classes of Unity. Everything else is behind "All fields", because a renderer alone has 40 of them.
 * The names are written like in the class, with or without m_ and with any case.
 */
const highlights = new Map(Object.entries({
	Transform: ['LocalPosition', 'LocalRotation', 'LocalScale'],
	RectTransform: ['AnchoredPosition', 'SizeDelta', 'AnchorMin', 'AnchorMax', 'Pivot', 'LocalRotation', 'LocalScale'],
	MeshFilter: ['Mesh'],
	Light: ['Type', 'Color', 'Intensity', 'Range', 'SpotAngle'],
	Camera: ['FieldOfView', 'Orthographic', 'OrthographicSize', 'NearClipPlane', 'FarClipPlane'],
	SpriteRenderer: ['Sprite', 'Color', 'DrawMode', 'Size'],
	BoxCollider: ['Center', 'Size', 'IsTrigger'],
	SphereCollider: ['Center', 'Radius', 'IsTrigger'],
	CapsuleCollider: ['Center', 'Radius', 'Height', 'IsTrigger'],
	MeshCollider: ['Mesh', 'Convex', 'IsTrigger'],
	Rigidbody: ['Mass', 'UseGravity', 'IsKinematic'],
	Animator: ['Controller', 'Avatar'],
	AudioSource: ['AudioClip', 'Volume', 'Loop'],
}));

const plainName = name => name.toLowerCase().replace(/^m_|[^a-z0-9]/g, '');

/** A rotation as degrees around x, y and z, like the inspector of Unity shows it. */
export function toDegrees([x, y, z, w]) {
	const degrees = radians => Math.round(radians * 18000 / Math.PI) / 100 + 0;
	return [
		degrees(Math.asin(Math.min(1, Math.max(-1, 2 * (w * x - y * z))))),
		degrees(Math.atan2(2 * (w * y + x * z), 1 - 2 * (x * x + y * y))),
		degrees(Math.atan2(2 * (w * z + x * y), 1 - 2 * (x * x + z * z))),
	];
}

/** The numbers of a field that has only the given children, like x, y and z, or null. */
function numbersOf(field, names) {
	const { c: children } = field;
	const fits = children !== undefined && field.l === undefined && children.length === names.length
		&& children.every(({ n, v }, i) => typeof v === 'number' && plainName(n) === names[i]);
	return fits ? children.map(child => child.v) : null;
}

/** The name of a downloaded file from the header Content-Disposition. */
export function fileNameOf(disposition, otherwise) {
	const encoded = /filename\*=UTF-8''([^;]+)/i.exec(disposition ?? '');
	if (encoded !== null) {
		return decodeURIComponent(encoded[1]);
	}
	return /filename="?([^";]+)"?/i.exec(disposition ?? '')?.[1] ?? otherwise;
}

export class Panel {
	#state;
	#codeView;
	#content = create('div', {});
	/** Stays when something else is selected, because saving can take longer. */
	#notice = create('p', { className: 'sv-notice', role: 'status' });
	#hideButton = null;
	#saveButtons = [];
	#isSaving = false;
	#request = null;
	/** The object that the details are about, or -1. */
	#shown = -1;

	constructor(element, state, codeView) {
		this.#state = state;
		this.#codeView = codeView;
		element.replaceChildren(this.#notice, this.#content);
		this.#showNothing();
		state.addEventListener('scene', () => this.#showNothing());
		state.addEventListener('hidden', () => this.#updateHideButton());
		state.addEventListener('select', ({ detail: { object } }) => {
			if (object < 0) {
				this.#showNothing();
			} else if (object !== this.#shown) {
				this.#load(object);
			}
		});
	}

	#showNothing() {
		this.#request?.abort();
		this.#shown = -1;
		this.#hideButton = null;
		this.#content.replaceChildren(create('p', { className: 'sv-quiet' }, this.#state.texts.help_text));
	}

	async #load(object) {
		this.#request?.abort();
		this.#shown = object;
		const request = this.#request = new AbortController();
		const head = this.#createHead(object);
		// Everything that the page knows itself is there at once. The old details stay until the new ones come or it takes long.
		const wait = setTimeout(() => this.#content.replaceChildren(...head), waitDelay);
		const more = await this.#askDetails(object, request.signal);
		clearTimeout(wait);
		if (request.signal.aborted) {
			// Something else is selected by now.
			return;
		}
		this.#content.replaceChildren(...head, ...more);
	}

	async #askDetails(object, signal) {
		const { texts } = this.#state;
		let response;
		let text;
		try {
			response = await fetch(this.#state.url('Object.json', { Index: object }), { signal });
			text = await response.text();
		} catch {
			return signal.aborted ? [] : this.#createError(texts.offline);
		}
		if (signal.aborted) {
			return [];
		}
		if (response.ok) {
			return this.#createDetails(JSON.parse(text));
		}
		if (response.status === 410) {
			this.#state.addProblem({ kind: 'gone', text: texts.gone });
			return this.#createError(texts.gone);
		}
		return this.#createError(text);
	}

	#createError(text) {
		// Asking again is only a click away.
		this.#shown = -1;
		return [create('p', { className: 'text-warning', role: 'alert' }, text)];
	}

	#createHead(object) {
		const { scene } = this.#state;
		const above = [];
		for (let i = scene.parents[object]; i >= 0 && above.length <= maxAncestors; i = scene.parents[i]) {
			above.unshift(i);
		}
		const isCut = above.length > maxAncestors;
		const path = above.slice(isCut ? 1 : 0).flatMap(parent => [this.#objectButton(parent, scene.name(parent)), ' / ']);
		return [
			create('h2', { className: 'sv-name' }, displayName(scene.name(object))),
			create('div', { className: 'sv-path' }, isCut ? '\u2026 / ' : null, ...path),
		];
	}

	#createDetails(details) {
		const { texts, scene } = this.#state;
		const { index, why, layer, tag, text = null, mesh, materials, components } = details;
		// An object without anything of its own is no surprise when there is something below it.
		const reason = why === 'nothing' && canDraw(scene, index) ? undefined : texts[`why_${why}`];
		return [
			reason === undefined ? null : create('p', { className: 'text-warning' }, reason),
			text === null ? null : this.#createText(text),
			this.#createActions(details),
			this.#createFields([{ n: 'layer', v: layer }, { n: 'tag', v: tag }]),
			mesh === null ? null : this.#createMesh(mesh),
			materials.length === 0 ? null : foldable(create('summary', {}, texts.materials), () => materials.map(material => this.#createMaterial(material)), { open: true, className: 'sv-part' }),
			...components.map(component => this.#createComponent(component)),
		].filter(child => child !== null);
	}

	/** What the object says, with everything that is known about it. The characters are the ones of the game, tags too. */
	#createText({ value, why, letters, font, size }) {
		const { texts } = this.#state;
		const problem = why === null ? '' : [texts[`text_${why}`] ?? why, displayText(letters)].filter(part => part !== '').join(' ');
		return foldable(create('summary', {}, texts.text), () => [
			value === '' ? create('p', { className: 'sv-quiet' }, texts.text_empty) : create('p', { className: 'sv-words', dir: 'auto' }, displayText(value, longestText)),
			problem === '' ? '' : create('p', { className: 'text-warning' }, problem),
			this.#createFields([{ n: 'font', a: font }, { n: 'size', v: size }]),
			create('p', { className: 'sv-quiet' }, texts.text_note),
		], { open: true, className: 'sv-part' });
	}

	#createActions({ index, name, url, root }) {
		const { texts } = this.#state;
		this.#hideButton = button('', () => this.#state.toggleHidden(index));
		this.#updateHideButton(index);
		const save = (text, whole, className) => {
			const element = button(text, () => this.#save(index, whole, whole === 1 ? root.name : name), className);
			element.disabled = this.#isSaving;
			this.#saveButtons.push(element);
			return element;
		};
		this.#saveButtons = [];
		const hasRoot = root.index !== index || root.skinned;
		return create('div', { className: 'sv-actions' },
			button(texts.fly, () => this.#state.select(index, { fly: true })),
			this.#hideButton,
			!hasRoot ? save(texts.save, 0) : create('details', { className: 'sv-menu' },
				create('summary', { className: 'btn btn-sm btn-secondary' }, texts.save),
				create('div', {}, save(texts.save_object, 0, 'dropdown-item'), save(format(texts.save_root, displayName(root.name)), 1, 'dropdown-item'))),
			pageLink(url, texts.page, 'btn btn-sm btn-secondary'));
	}

	#updateHideButton(object = this.#state.selected) {
		if (this.#hideButton !== null) {
			this.#hideButton.textContent = this.#state.hidden[object] === 1 ? this.#state.texts.unhide : this.#state.texts.hide;
		}
	}

	/** Loads the file first and saves it then, so an error is a sentence here and not a broken file. */
	async #save(index, whole, name) {
		const { texts } = this.#state;
		this.#setSaving(true);
		this.#notice.className = 'sv-notice';
		this.#notice.textContent = `${displayName(name)}: ${texts.saving}`;
		let text = '';
		try {
			const response = await fetch(this.#state.url('Model.glb', { Index: index, Whole: whole }));
			if (response.ok) {
				const address = URL.createObjectURL(await response.blob());
				create('a', { href: address, download: fileNameOf(response.headers.get('Content-Disposition'), `${name}.glb`) }).click();
				// The browser needs it a little longer.
				setTimeout(() => URL.revokeObjectURL(address), 60000);
				text = decodeURIComponent(response.headers.get('X-Viewer-Note') ?? '');
			} else {
				text = response.status === 410 ? texts.gone : await response.text();
			}
		} catch {
			text = texts.offline;
		}
		this.#notice.className = 'sv-notice text-warning';
		this.#notice.textContent = text === '' ? '' : `${displayName(name)}: ${text}`;
		this.#setSaving(false);
	}

	#setSaving(isSaving) {
		this.#isSaving = isSaving;
		for (const element of this.#saveButtons) {
			element.disabled = isSaving;
			element.closest('details')?.removeAttribute('open');
		}
	}

	#createMesh({ name, url, vertices, triangles }) {
		return foldable(create('summary', {}, this.#state.texts.mesh), () => [
			this.#createLink({ name, url }),
			this.#createFields([{ n: 'vertices', v: vertices }, { n: 'triangles', v: triangles }]),
		], { open: true, className: 'sv-part' });
	}

	#createMaterial({ name, url, shader, color, colorProperty, textures }) {
		const { texts } = this.#state;
		return create('div', { className: 'sv-material' },
			this.#createSwatch(color),
			this.#createLink({ name, url }),
			shader === null ? null : create('div', { className: 'sv-quiet' }, this.#createLink(shader)),
			colorProperty === null ? null : create('div', { className: 'sv-quiet' }, format(texts.material_note, colorProperty)),
			textures.length === 0 ? null : this.#createFields(textures.map(texture => ({ n: texture.property, a: texture }))));
	}

	#createComponent(component) {
		const { texts } = this.#state;
		const { class: type, on, script, fields, problem } = component;
		const wanted = highlights.get(type)?.map(name => fields.find(field => plainName(field.n) === plainName(name))).filter(field => field !== undefined) ?? [];
		const summary = create('summary', {}, displayName(type));
		if (!on) {
			summary.className = 'sv-off';
			summary.append(' ', create('input', { type: 'checkbox', className: 'form-check-input', disabled: true, 'aria-label': type }));
		}
		return foldable(summary, () => {
			const links = [pageLink(component.url, texts.page)];
			if (script !== undefined) {
				const fullName = script.namespace === '' ? script.name : `${script.namespace}.${script.name}`;
				links.unshift(button(texts.code, () => this.#codeView.show(script.code, fullName)), create('span', { className: 'sv-quiet' }, displayText(`${fullName} (${script.assembly})`)));
			}
			const parts = [create('div', { className: 'sv-links' }, ...links)];
			if (problem !== null) {
				parts.push(create('p', { className: 'text-warning' }, displayText(problem)));
			}
			const all = () => [
				this.#createFields(fields),
				component.cut ? create('p', { className: 'sv-quiet' }, pageLink(component.url, texts.fields_cut)) : '',
			];
			if (wanted.length === 0) {
				parts.push(...all());
			} else {
				parts.push(this.#createFields(wanted), foldable(create('summary', {}, texts.fields), all));
			}
			return parts;
		}, { open: script !== undefined || wanted.length > 0 || problem !== null, className: 'sv-part' });
	}

	#createFields(fields) {
		return create('table', { className: 'sv-fields' }, create('tbody', {}, ...fields.map(field =>
			create('tr', {}, create('th', { scope: 'row' }, displayText(field.n)), create('td', {}, ...this.#createValue(field))))));
	}

	#createValue(field) {
		const { texts } = this.#state;
		if (field.a !== undefined) {
			return [field.a === null ? create('span', { className: 'sv-quiet' }, texts.none) : this.#createLink(field.a)];
		}
		if (field.c === undefined) {
			return [field.v === '' ? '""' : displayText(String(field.v))];
		}

		const color = numbersOf(field, ['r', 'g', 'b', 'a']);
		if (color !== null) {
			return [this.#createSwatch(color), color.join(', ')];
		}
		const rotation = numbersOf(field, ['x', 'y', 'z', 'w']);
		if (rotation !== null && plainName(field.n).endsWith('rotation')) {
			return [toDegrees(rotation).map(value => `${value}\u00b0`).join(', ')];
		}
		const numbers = rotation ?? numbersOf(field, ['x', 'y', 'z']) ?? numbersOf(field, ['x', 'y']);
		if (numbers !== null) {
			return [numbers.join(', ')];
		}

		const length = field.l ?? field.c.length;
		const count = format(texts.list, length);
		return length === 0 ? [count] : [foldable(create('summary', {}, count), () => [
			this.#createFields(field.c),
			length > field.c.length ? create('p', { className: 'sv-quiet' }, texts.fields_cut) : '',
		])];
	}

	#createSwatch([r, g, b, a]) {
		const element = create('span', { className: 'sv-swatch', 'aria-hidden': 'true' });
		const level = value => Math.round(Math.min(1, Math.max(0, value)) * 255);
		element.style.backgroundColor = `rgba(${level(r)}, ${level(g)}, ${level(b)}, ${Math.min(1, Math.max(0, a))})`;
		return element;
	}

	/** Something in this scene is selected, everything else has a page. */
	#createLink({ name, class: type, url, object }) {
		const kind = type === undefined ? null : create('span', { className: 'sv-quiet' }, ` ${displayText(type)}`);
		const link = object === undefined ? pageLink(url, displayName(name)) : this.#objectButton(object, name);
		return create('span', { className: 'sv-link' }, link, kind);
	}

	#objectButton(object, name) {
		return button(displayName(name), () => this.#state.select(object, { fly: false }), 'btn btn-link');
	}
}
