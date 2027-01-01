// The C# of a script, over the lower half of the picture.

import { button, create, displayText } from './scene_viewer_dom.js';
import { displayName } from './scene_viewer_state.js';

/** Most answers are faster than this, in milliseconds. Only the first one of an assembly takes long. */
const waitDelay = 300;
/** More pieces than this take the browser seconds, so code with a table of numbers has no colors. */
const maxPieces = 50000;

const keywords = new Set(('abstract as async await base bool break byte case catch char checked class const continue decimal default delegate do double else '
	+ 'enum event explicit extern false finally fixed float for foreach get goto if implicit in init int interface internal is lock long namespace new null object '
	+ 'operator out override params partial private protected public readonly record ref return sbyte sealed set short sizeof stackalloc static string struct '
	+ 'switch this throw true try typeof uint ulong unchecked unsafe ushort using value var virtual void volatile when where while yield').split(' '));

/** Comments, texts (with @ they have no backslashes), characters, numbers and words. */
const token = /(\/\/[^\n]*|\/\*[^]*?(?:\*\/|$))|([$@]*@\$?"(?:""|[^"])*"?|\$?"(?:\\.|[^"\\\n])*"?|'(?:\\.|[^'\\\n])*'?)|\b(\d[\w.]*)|([A-Za-z_]\w*)/g;

/** Cuts code into pieces of [kind, text]. The kind is '' for everything without a color. */
export function colorCode(code) {
	const pieces = [];
	let at = 0;
	const add = (kind, text) => {
		const last = pieces.at(-1);
		if (last !== undefined && last[0] === kind) {
			last[1] += text;
		} else if (text !== '') {
			pieces.push([kind, text]);
		}
	};
	for (const match of code.matchAll(token)) {
		const [text, comment, string, number, word] = match;
		add('', code.slice(at, match.index));
		at = match.index + text.length;
		add(comment !== undefined ? 'comment' : string !== undefined ? 'string' : number !== undefined ? 'number' : keywords.has(word) ? 'keyword' : '', text);
	}
	add('', code.slice(at));
	return pieces;
}

export class CodeView {
	#element;
	#state;
	#title = create('h2', { className: 'sv-name' });
	#copy;
	#close;
	#body = create('div', { className: 'sv-code-body', tabIndex: 0 });
	#code = '';
	/** Where the focus was before. */
	#opener = null;
	#request = null;

	constructor(element, state) {
		this.#element = element;
		this.#state = state;
		this.#copy = button(state.texts.copy, () => this.#copyCode());
		this.#close = button(state.texts.close, () => this.close());
		element.setAttribute('role', 'region');
		element.setAttribute('aria-label', state.texts.code);
		element.replaceChildren(create('header', {}, this.#title, this.#copy, this.#close), this.#body);
		element.addEventListener('keydown', event => {
			if (event.key === 'Escape') {
				event.preventDefault();
				this.close();
			}
		});
		state.addEventListener('scene', () => this.close());
	}

	/** Opens with the code from an address. The title is the name of the script. */
	async show(url, title) {
		const { texts } = this.#state;
		this.#request?.abort();
		const request = this.#request = new AbortController();
		if (this.#element.hidden) {
			this.#opener = document.activeElement;
		}
		this.#title.textContent = displayName(title);
		this.#code = '';
		this.#copy.disabled = true;
		this.#body.replaceChildren();
		this.#element.hidden = false;
		this.#body.focus();

		const wait = setTimeout(() => this.#say(texts.code_wait), waitDelay);
		let response = null;
		let text = texts.offline;
		try {
			response = await fetch(url, { signal: request.signal });
			text = await response.text();
		} catch {
			response = null;
		}
		clearTimeout(wait);
		if (request.signal.aborted) {
			return;
		}
		if (response?.ok) {
			this.#write(text);
		} else {
			this.#say(response?.status === 409 ? texts.code_busy : text, button(texts.reload, () => this.show(url, title)));
		}
	}

	close() {
		this.#request?.abort();
		if (!this.#element.hidden) {
			this.#element.hidden = true;
			this.#body.replaceChildren();
			this.#opener?.focus();
			this.#opener = null;
		}
	}

	#say(text, ...more) {
		this.#body.replaceChildren(create('p', { role: 'status' }, text), ...more);
	}

	#write(code) {
		this.#code = code;
		this.#copy.disabled = false;
		// Characters that turn the direction of text could make the code look like something else.
		const visible = displayText(code, Infinity).replace(/\r\n?/g, '\n');
		const lines = visible.split('\n').length - (visible.endsWith('\n') ? 1 : 0);
		const numbers = create('pre', { className: 'sv-lines', 'aria-hidden': 'true' }, Array.from({ length: lines }, (_, i) => i + 1).join('\n'));
		const pieces = colorCode(visible);
		const text = create('code', {});
		// One call with all of them has more arguments than some browsers allow.
		for (const [kind, piece] of pieces.length > maxPieces ? [['', visible]] : pieces) {
			text.append(kind === '' ? piece : create('span', { className: `sv-${kind}` }, piece));
		}
		this.#body.replaceChildren(numbers, create('pre', { className: 'sv-text' }, text));
		this.#body.scrollTop = 0;
	}

	async #copyCode() {
		try {
			await navigator.clipboard.writeText(this.#code);
		} catch {
			// Not allowed, for example because the page is not from this computer. Then it is ready to be copied with the keys.
			getSelection().selectAllChildren(this.#body.lastChild);
			return;
		}
		const { copy } = this.#state.texts;
		this.#copy.textContent = `${copy} \u2713`;
		setTimeout(() => { this.#copy.textContent = copy; }, 1500);
	}
}
