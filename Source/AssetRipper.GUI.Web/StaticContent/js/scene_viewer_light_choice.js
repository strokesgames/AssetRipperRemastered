// Which kind of light a scene starts with. The light of the game shows a scene like a player sees it, but many scenes have none
// before their scripts run, and then it is only dark.

const key = 'scene-viewer-light';
const choices = ['bright', 'game', 'colors'];

/** Everything below this is black for a person, from 0 to 1. */
const black = 0.06;
/** With more black than this, the shape of the scene cannot be seen any more. */
const mostBlack = 0.7;
/** So many looks in a row have to find everything loaded. The textures are only asked for after the picture with the meshes. */
const looksBeforeMeasure = 5;

/** A browser can forbid it, and then it is already an error to ask for it. */
const ownStorage = () => globalThis.sessionStorage;

/** What somebody chose in another scene, or null. */
export function readChoice(getStorage = ownStorage) {
	try {
		const light = getStorage().getItem(key);
		return choices.includes(light) ? light : null;
	} catch {
		return null;
	}
}

/** Remembers what somebody chose, for the next scenes. */
export function saveChoice(light, getStorage = ownStorage) {
	try {
		getStorage().setItem(key, light);
	} catch {
		// Then the next scene starts with its own light.
	}
}

/** Whether the viewer can show the light of a game. The units of the lights of the pipeline hdrp are not known well enough. */
export const canShowGameLight = ({ pipeline }) => pipeline !== 'hdrp';

/** The light for the first picture. Ambient light alone is not enough, every new scene has that. */
export function firstLight(header, choice) {
	if (choice !== null && (choice !== 'game' || canShowGameLight(header))) {
		return choice;
	}
	const hasLight = header.lightmaps.some(texture => texture >= 0) || header.lights.some(({ intensity, color }) => intensity > 0 && Math.max(...color) > 0);
	return hasLight && canShowGameLight(header) ? 'game' : 'bright';
}

/**
 * Whether a finished picture is nearly black in the light of the game. Both arrays have the brightness of the same places from 0
 * to 1, once in the light of the game and once in the bright one. What is black in both is a black object and does not count.
 */
export function isTooDark(game, bright) {
	let seen = 0;
	let lost = 0;
	bright.forEach((value, i) => {
		if (value > black) {
			seen++;
			lost += game[i] <= black ? 1 : 0;
		}
	});
	return seen > 0 && lost / seen > mostBlack;
}

/** Decides with which light the page shows a scene. setLight(light) changes it. */
export class LightChoice {
	#setLight;
	#getStorage;
	/** Whether the light stays. Without a choice, the light of the game only stays when something can be seen in it. */
	#isSure = true;
	#quietLooks = 0;

	constructor(setLight, getStorage = ownStorage) {
		this.#setLight = setLight;
		this.#getStorage = getStorage;
	}

	/** Takes the description of a new scene. */
	open(header) {
		const choice = readChoice(this.#getStorage);
		const light = firstLight(header, choice);
		this.#isSure = choice !== null || light !== 'game';
		this.#quietLooks = 0;
		this.#setLight(light);
	}

	/** Somebody wants this light, now and in the next scenes. */
	choose(light) {
		this.#isSure = true;
		saveChoice(light, this.#getStorage);
		this.#setLight(light);
	}

	/**
	 * Takes how much is loaded, again and again. When everything is there, it becomes clear whether something can be seen in the
	 * light of the game. measure(light) gives the brightness of the picture, see isTooDark, and is only called once for a scene.
	 */
	look({ meshes, textures }, measure) {
		const isComplete = [meshes, textures].every(([done, all]) => done === all);
		this.#quietLooks = isComplete ? this.#quietLooks + 1 : 0;
		if (this.#isSure || this.#quietLooks < looksBeforeMeasure) {
			return;
		}
		this.#isSure = true;
		const bright = measure('bright');
		if (isTooDark(measure('game'), bright)) {
			this.#setLight('bright');
		}
	}
}
