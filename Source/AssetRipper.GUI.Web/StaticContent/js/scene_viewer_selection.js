// What belongs to an object in the picture. The renderer draws it and the loader loads it, so both ask here.

/** One byte for each object: 1 for the given one and everything below it. */
export function findBelow({ count, parents }, object) {
	const inside = new Uint8Array(count);
	if (object < 0) {
		return inside;
	}
	inside[object] = 1;
	for (let i = object + 1; i < count; i++) {
		if (parents[i] >= 0 && inside[parents[i]] === 1) {
			inside[i] = 1;
		}
	}
	return inside;
}

/** Whether the game shows nothing that the viewer can draw. */
export const isEmpty = ({ groups }) => groups.every(({ shown }) => shown === 0);

/** Whether the viewer can draw anything at or below an object, also when the game does not show it. */
export function canDraw(scene, object) {
	const inside = findBelow(scene, object);
	return scene.instances.some((other, i) => i % 2 === 0 && inside[other] === 1);
}

/**
 * The instances that come into the picture only because an object is selected: [number of the group, number of the instance].
 *
 * The game does not show them, because something is off or because there is a more detailed version. All of them would be too much:
 * the first object of a scene has thousands of them below it. So the rest of a visible object stays away, and everything comes
 * when the game shows nothing of the selected object at all. Then it looks as if the object was on: only the best version of each thing
 * is there.
 */
export function findExtras({ groups, instances, instanceFlags }, object, inside) {
	const extras = [];
	if (object < 0) {
		return extras;
	}
	let nothingShown = true;
	groups.forEach((group, number) => {
		for (let i = group.first; i < group.first + group.count; i++) {
			if (inside[instances[2 * i]] === 0) {
				continue;
			}
			if (i < group.first + group.shown) {
				nothingShown = false;
			} else {
				extras.push([number, i]);
			}
		}
	});
	if (!nothingShown) {
		return extras.filter(([, i]) => instances[2 * i] === object);
	}
	const best = extras.filter(([, i]) => instanceFlags[i] === 0);
	// A worse version alone was selected on purpose.
	return best.length > 0 ? best : extras;
}

/** The groups that have something of the selected object that is or will be in the picture. */
export function findGroups({ groups, instances }, inside, extras) {
	const numbers = new Set(extras.map(([number]) => number));
	groups.forEach((group, number) => {
		for (let i = group.first; i < group.first + group.shown && !numbers.has(number); i++) {
			if (inside[instances[2 * i]] === 1) {
				numbers.add(number);
			}
		}
	});
	return [...numbers];
}
