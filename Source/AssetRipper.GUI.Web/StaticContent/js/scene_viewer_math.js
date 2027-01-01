// The camera as numbers. Unity's coordinates: x right, y up, z forward, left handed.
//
// A camera is { position: [x, y, z], yaw, pitch, fov, height }. Angles are in radians, fov goes from the top to the bottom, and
// height is null or half the height of a view without perspective. A matrix of an object is 12 numbers, three rows of x, y, z
// and the place. No matrix means that the points are in the world already.

/** Nothing closer to the camera than this is drawn. */
const nearest = 0.05;
/** A view without perspective shows this much in front of the camera and behind it. */
const flatDepth = 10000;

function axes({ yaw, pitch }) {
	const [sinYaw, cosYaw, sinPitch, cosPitch] = [Math.sin(yaw), Math.cos(yaw), Math.sin(pitch), Math.cos(pitch)];
	return {
		right: [cosYaw, 0, -sinYaw],
		up: [-sinPitch * sinYaw, cosPitch, -sinPitch * cosYaw],
		forward: [cosPitch * sinYaw, sinPitch, cosPitch * cosYaw],
	};
}

export const dot = (a, b) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2];

/**
 * The matrix for WebGL (column after column) and the directions of the camera.
 *
 * scaleX and scaleY say how many halves of the picture one unit has, with perspective at a distance of 1. flat means that there
 * is no perspective. The far end is infinitely far away, and near can move away from the camera when nothing is close to it,
 * which makes the depth more exact.
 */
export function viewProjection(camera, aspect, near = nearest) {
	const { right, up, forward } = axes(camera);
	const flat = camera.height !== null && camera.height !== undefined;
	const scaleY = flat ? 1 / camera.height : 1 / Math.tan(camera.fov / 2);
	const scaleX = scaleY / aspect;
	const x = -dot(right, camera.position);
	const y = -dot(up, camera.position);
	const z = -dot(forward, camera.position);
	const start = Math.max(near, nearest);
	const [depthScale, depthMove, wScale] = flat ? [1 / flatDepth, 0, 0] : [1, -2 * start, 1];
	const matrix = new Float32Array(16);
	for (let i = 0; i < 3; i++) {
		matrix[4 * i] = right[i] * scaleX;
		matrix[4 * i + 1] = up[i] * scaleY;
		matrix[4 * i + 2] = forward[i] * depthScale;
		matrix[4 * i + 3] = forward[i] * wScale;
	}
	matrix[12] = x * scaleX;
	matrix[13] = y * scaleY;
	matrix[14] = z * depthScale + depthMove;
	matrix[15] = flat ? 1 : z;
	return { matrix, right, up, forward, scaleX, scaleY, flat };
}

/**
 * The line of sight through a point of the picture, x and y from the top left corner in the units of width and height.
 *
 * start is the distance along the line where the picture begins. It is negative without perspective, because such a view also
 * shows what is behind the camera.
 */
export function rayThrough(camera, x, y, width, height) {
	const { right, up, forward, scaleX, scaleY, flat } = viewProjection(camera, width / height);
	const sideways = (2 * x / width - 1) / scaleX;
	const upwards = (1 - 2 * y / height) / scaleY;
	const moved = from => from.map((value, i) => value + right[i] * sideways + up[i] * upwards);
	if (flat) {
		return { origin: moved(camera.position), direction: forward, start: -flatDepth };
	}
	const direction = moved(forward);
	const length = Math.hypot(...direction);
	return { origin: [...camera.position], direction: direction.map(value => value / length), start: nearest * length };
}

/** A point after the matrix that starts at a place in worlds, or as it is when that place is negative. */
export function movePoint(worlds, at, x, y, z) {
	if (at < 0) {
		return [x, y, z];
	}
	return [
		worlds[at] * x + worlds[at + 1] * y + worlds[at + 2] * z + worlds[at + 3],
		worlds[at + 4] * x + worlds[at + 5] * y + worlds[at + 6] * z + worlds[at + 7],
		worlds[at + 8] * x + worlds[at + 9] * y + worlds[at + 10] * z + worlds[at + 11],
	];
}

/** How much the matrix makes a mesh larger, in the direction where it does it most. */
export function largestScale(worlds, at) {
	return at < 0 ? 1 : Math.max(
		Math.hypot(worlds[at], worlds[at + 4], worlds[at + 8]),
		Math.hypot(worlds[at + 1], worlds[at + 5], worlds[at + 9]),
		Math.hypot(worlds[at + 2], worlds[at + 6], worlds[at + 10]));
}

/** The matrix backwards, or null when it makes everything flat. */
export function inverse(worlds, at) {
	if (at < 0) {
		return [1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0];
	}
	const [a, b, c, x, d, e, f, y, g, h, i, z] = worlds.subarray(at, at + 12);
	const [p, q, r] = [e * i - f * h, f * g - d * i, d * h - e * g];
	const determinant = a * p + b * q + c * r;
	if (determinant === 0 || !Number.isFinite(1 / determinant)) {
		return null;
	}
	const rows = [p, c * h - b * i, b * f - c * e, q, a * i - c * g, c * d - a * f, r, b * g - a * h, a * e - b * d].map(value => value / determinant);
	const back = row => -(rows[row] * x + rows[row + 1] * y + rows[row + 2] * z);
	return [rows[0], rows[1], rows[2], back(0), rows[3], rows[4], rows[5], back(3), rows[6], rows[7], rows[8], back(6)];
}

/** The place in the box of a mesh that is closest to a point of the world. Without an inverse it is the middle of the box. */
export function closestPoint(box, worlds, at, inverted, point) {
	const inside = inverted === null
		? [0, 1, 2].map(i => (box[i] + box[i + 3]) / 2)
		: movePoint(inverted, 0, ...point).map((value, i) => Math.min(Math.max(value, box[i]), box[i + 3]));
	return movePoint(worlds, at, ...inside);
}

export const distance = (a, b) => Math.hypot(a[0] - b[0], a[1] - b[1], a[2] - b[2]);
