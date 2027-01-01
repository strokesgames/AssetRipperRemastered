// Small helpers to make elements. Text always goes in as text, so nothing from a game is ever read as HTML.

/**
 * Makes an element. Names with a dash and `role` become attributes, everything else is a property of the element.
 * Children are elements or strings, null is left out.
 */
export function create(tag, properties = {}, ...children) {
	const element = document.createElement(tag);
	for (const [name, value] of Object.entries(properties)) {
		if (name === 'role' || name.includes('-')) {
			element.setAttribute(name, value);
		} else {
			element[name] = value;
		}
	}
	element.append(...children.filter(child => child !== null));
	return element;
}

/** A button that does something in this page. */
export function button(text, action, className = 'btn btn-sm btn-secondary') {
	const element = create('button', { type: 'button', className }, text);
	element.addEventListener('click', action);
	return element;
}

/** A link to a page of the program, in a new tab, because the scene would have to be loaded again after coming back. */
export function pageLink(url, text, className = '') {
	return create('a', { href: url, target: '_blank', rel: 'noopener', className }, text);
}

/** Elements that can be opened. What is inside is made when somebody opens it, because most things stay closed. */
export function foldable(summary, fill, { open = false, className = '' } = {}) {
	const element = create('details', { className }, summary);
	let filled = false;
	const show = () => {
		if (element.open && !filled) {
			filled = true;
			element.append(...fill());
		}
	};
	element.addEventListener('toggle', show);
	element.open = open;
	show();
	return element;
}

/** Puts values into the places {0}, {1} of a text. Numbers are written like the person is used to. */
export function format(text, ...values) {
	return text.replace(/\{(\d)\}/g, (place, index) => {
		const value = values[index];
		return value === undefined ? place : typeof value === 'number' ? value.toLocaleString() : value;
	});
}

/** Like displayName, but for longer texts: they can be empty and have several lines. */
export function displayText(text, longest = 2000) {
	const visible = text.replace(/[\u0000-\u0008\u000b\u000c\u000e-\u001f\u007f-\u009f\u061c\u200e\u200f\u2028-\u202e\u2066-\u2069]/g, '\u25a1');
	return visible.length > longest ? `${visible.slice(0, longest)}\u2026` : visible;
}
