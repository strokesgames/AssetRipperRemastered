// The filter of the page with the lists of scenes and prefabs.

/** Hides the rows whose name does not have the text. A row has its name in the first cell. */
export function filterRows(rows, text) {
	const wanted = text.trim().toLowerCase();
	for (const row of rows) {
		row.hidden = !row.cells[0].textContent.toLowerCase().includes(wanted);
	}
}

const input = globalThis.document?.getElementById('sv-filter');
if (input) {
	const rows = [...document.querySelectorAll('.sv-list tbody tr')];
	input.addEventListener('input', () => filterRows(rows, input.value));
	// A browser can remember the text when somebody comes back.
	filterRows(rows, input.value);
}
