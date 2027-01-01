// The lights of a game as numbers for the graphics card, and the choice which lamps light an object.
//
// A scene does not move, so the lamps of an object are chosen once and not in every frame. That way none of them can appear or
// vanish while the camera flies. Only few objects are reached by more lamps than one object can have, but these are the floors
// and roofs of whole levels. Their box is cut into cells, and each cell has its own lamps.

import { closestPoint, distance, dot, inverse, largestScale, movePoint } from './scene_viewer_math.js';

/** So many lamps can light one object, or one cell of a large object. */
export const lampsPerInstance = 8;
/** The number that fills the places of an object with fewer lamps. */
export const noLamp = 0xffff;
/** Stands in the first place when the lamps are in cells. Then the numbers of cells in x, y and z follow, and where the cells start, in two parts. */
export const lampsInCells = 0xfffe;
/** So many numbers belong to one lamp: place and range, color and 1 for a spot light, direction, how sharp its edge is and where it ends. */
export const numbersPerLamp = 16;
/** So many lamps are in one row of their table. */
export const lampsPerRow = 256;

const sunCount = 2;
const largestCellCount = 1024;
/** A cell is not smaller than this, because lamps reach further anyway. */
const smallestCell = 2;

/** Colors are stored for the eye. Light is calculated with them as the amount of light, unless the game itself does not do that. */
export const toLight = (color, linear) => color.map(value => linear ? Math.max(value, 0) ** 2.2 : Math.max(value, 0));

/** The old pipeline makes the color and the intensity together linear, the others only the color. */
function colorOf({ color, intensity }, { linear, pipeline }) {
	return pipeline === 'builtin'
		? toLight(color.map(value => value * intensity), linear)
		: toLight(color, linear).map(value => value * intensity);
}

/** Reads the lights of a scene. suns are the strongest lights without a place, lamps the ones with one. */
export function readLights({ header, worlds }) {
	const suns = [];
	const lamps = [];
	for (const light of header.lights) {
		const at = 12 * light.object;
		const color = colorOf(light, header);
		const forward = [worlds[at + 2], worlds[at + 6], worlds[at + 10]];
		const length = Math.hypot(...forward) || 1;
		const direction = forward.map(value => value / length);
		const strength = Math.max(...color);
		if (!(strength > 0)) {
			continue;
		}
		if (light.type === 'directional') {
			suns.push({ direction, color, strength, baked: light.baked });
		} else if (light.range > 0) {
			const spot = light.type === 'spot';
			const [outer, inner] = light.angles.map(angle => Math.cos(Math.min(angle, 179) * Math.PI / 360));
			lamps.push({
				place: [worlds[at + 3], worlds[at + 7], worlds[at + 11]], range: light.range, color, strength, baked: light.baked,
				spot, direction, outer: spot ? outer : -1, inner: Math.max(inner, outer + 0.001),
			});
		}
	}
	suns.sort((a, b) => b.strength - a.strength);
	return { suns: suns.slice(0, sunCount), lamps: lamps.slice(0, lampsInCells), inverseSquare: header.pipeline !== 'builtin' };
}

/** The table of all lamps with whole rows, one lamp after the other. The shader reads each one as four colors of a texture. */
export function packLamps(lamps) {
	const numbers = new Float32Array(numbersPerLamp * lampsPerRow * Math.max(1, Math.ceil(lamps.length / lampsPerRow)));
	lamps.forEach(({ place, range, color, spot, direction, outer, inner }, i) => {
		numbers.set([...place, range, ...color, spot ? 1 : 0, ...direction, 1 / (inner - outer), -outer / (inner - outer)], numbersPerLamp * i);
	});
	return numbers;
}

/** How much of a lamp arrives at a distance. The shader has the same two formulas. */
export function weaken(far, range, inverseSquare) {
	const part = far / range;
	if (part >= 1) {
		return 0;
	}
	return inverseSquare
		? (1 - part ** 4) ** 2 / Math.max(far * far, 0.01)
		: Math.min(5 * (1 - part), 1) / (1 + 25 * part * part);
}

/**
 * Chooses the lamps of an instance of a mesh. Gives up to eight numbers of lamps, the strongest first. When more of them reach it,
 * the lamps of its cells go to the end of cells, and the eight numbers say where they are.
 */
export function chooseLamps(lights, box, worlds, at, withBaked, cells) {
	const found = findLamps(lights, box, worlds, at, withBaked);
	return found.length <= lampsPerInstance ? found : addCells(lights, found, box, worlds, at, cells);
}

/**
 * The numbers of all lamps that reach a mesh, the strongest first. What counts is the place of the mesh that is closest to the lamp,
 * so a lamp at the end of a long corridor is not weaker than one in the middle.
 */
function findLamps({ lamps, inverseSquare }, box, worlds, at, withBaked) {
	if (lamps.length === 0) {
		return [];
	}
	const inverted = inverse(worlds, at);
	const middle = closestPoint(box, worlds, at, null, null);
	const radius = Math.hypot(box[3] - box[0], box[4] - box[1], box[5] - box[2]) / 2 * largestScale(worlds, at);
	const found = [];
	for (let i = 0; i < lamps.length; i++) {
		const lamp = lamps[i];
		const far = distance(lamp.place, middle);
		if (far - radius >= lamp.range || (lamp.baked && !withBaked) || missesCone(lamp, middle, far, radius)) {
			continue;
		}
		const strength = lamp.strength * weaken(distance(lamp.place, closestPoint(box, worlds, at, inverted, lamp.place)), lamp.range, inverseSquare);
		if (strength > 0) {
			found.push({ i, strength, far });
		}
	}
	found.sort((a, b) => b.strength - a.strength || a.far - b.far);
	return found.map(({ i }) => i);
}

function addCells({ lamps, inverseSquare }, found, box, worlds, at, cells) {
	const start = cells.length / lampsPerInstance;
	const sides = [0, 1, 2].map(k => box[k + 3] - box[k]);
	const lengths = sides.map((side, k) => side * (at < 0 ? 1 : Math.hypot(worlds[at + k], worlds[at + 4 + k], worlds[at + 8 + k])));
	let edge = smallestCell;
	let counts;
	do {
		counts = lengths.map(length => Math.max(1, Math.ceil(length / edge)));
		edge *= 1.2;
	} while (counts[0] * counts[1] * counts[2] > largestCellCount);
	const radius = Math.hypot(...lengths.map((length, k) => length / counts[k])) / 2;
	for (let z = 0; z < counts[2]; z++) {
		for (let y = 0; y < counts[1]; y++) {
			for (let x = 0; x < counts[0]; x++) {
				const middle = movePoint(worlds, at, ...[x, y, z].map((cell, k) => box[k] + sides[k] * (cell + 0.5) / counts[k]));
				const strongest = [];
				for (const i of found) {
					const lamp = lamps[i];
					const far = distance(lamp.place, middle);
					if (far - radius < lamp.range && !missesCone(lamp, middle, far, radius)) {
						strongest.push({ i, strength: lamp.strength * weaken(Math.max(far - radius, 0), lamp.range, inverseSquare) });
					}
				}
				strongest.sort((a, b) => b.strength - a.strength);
				for (let k = 0; k < lampsPerInstance; k++) {
					cells.push(strongest[k]?.i ?? noLamp);
				}
			}
		}
	}
	return [lampsInCells, ...counts, start % 0x10000, Math.floor(start / 0x10000)];
}

function missesCone({ spot, place, direction, outer }, middle, far, radius) {
	if (!spot || far <= radius) {
		return false;
	}
	const toMiddle = middle.map((value, i) => (value - place[i]) / far);
	const angle = Math.acos(Math.min(Math.max(dot(toMiddle, direction), -1), 1));
	return angle - Math.asin(radius / far) > Math.acos(outer);
}
