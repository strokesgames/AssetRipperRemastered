// Which triangles are under the mouse. This file only calculates, it does not know the page or the graphics card.

import { inverse, movePoint } from './scene_viewer_math.js';

const trianglesPerBox = 64;

/** The line of sight in the space of a mesh. A distance along it is still a distance in the world. */
export function moveRay({ origin, direction }, inverted) {
	const start = movePoint(inverted, 0, ...origin);
	const end = movePoint(inverted, 0, ...origin.map((value, i) => value + direction[i]));
	return { origin: start, direction: end.map((value, i) => value - start[i]) };
}

/** Boxes around every 64 triangles, so that a click looks at few of them. boxes[submesh] has six numbers for each box. */
export function createBoxes({ positions, indices, ranges }) {
	const boxes = [];
	for (let submesh = 0; 2 * submesh < ranges.length; submesh++) {
		const first = ranges[2 * submesh];
		const count = ranges[2 * submesh + 1];
		const step = 3 * trianglesPerBox;
		const result = new Float32Array(6 * Math.ceil(count / step));
		for (let at = 0, box = 0; at < count; at += step, box += 6) {
			let ax = Infinity;
			let ay = Infinity;
			let az = Infinity;
			let bx = -Infinity;
			let by = -Infinity;
			let bz = -Infinity;
			for (let i = first + at; i < first + Math.min(at + step, count); i++) {
				const p = 3 * indices[i];
				const x = positions[p];
				const y = positions[p + 1];
				const z = positions[p + 2];
				ax = Math.min(ax, x);
				ay = Math.min(ay, y);
				az = Math.min(az, z);
				bx = Math.max(bx, x);
				by = Math.max(by, y);
				bz = Math.max(bz, z);
			}
			result.set([ax, ay, az, bx, by, bz], box);
		}
		boxes.push(result);
	}
	return boxes;
}

/** Whether a line meets a box between two distances. A line inside of a side of the box counts as a hit. */
export function meetsBox({ origin, direction }, box, at, start, end) {
	for (let i = 0; i < 3; i++) {
		const a = (box[at + i] - origin[i]) / direction[i];
		const b = (box[at + 3 + i] - origin[i]) / direction[i];
		// 0 divided by 0 is not a number, and no comparison with it is true. That is right: this pair of sides does not cut the line.
		const near = Math.min(a, b);
		const far = Math.max(a, b);
		if (near > start) {
			start = near;
		}
		if (far < end) {
			end = far;
		}
	}
	return start <= end;
}

/**
 * Finds where the line meets the triangles of a submesh. The line is in the space of the mesh, start is where the picture begins.
 *
 * cull is the one of the material: 0 hits both sides, 1 only backs, 2 only fronts. A triangle is seen from the front when its
 * corners go clockwise. Gives { distance, corners, weights } for the first one, or for every one with all.
 */
export function hitTriangles({ positions, indices, ranges }, boxes, submesh, ray, start, cull, all = false) {
	const first = ranges[2 * submesh];
	const end = first + ranges[2 * submesh + 1];
	const [ox, oy, oz] = ray.origin;
	const [dx, dy, dz] = ray.direction;
	const hits = [];
	let closest = Infinity;
	for (let run = first, box = 0; run < end; run += 3 * trianglesPerBox, box += 6) {
		if (!meetsBox(ray, boxes[submesh], box, start, closest)) {
			continue;
		}
		const last = Math.min(run + 3 * trianglesPerBox, end);
		for (let i = run; i + 2 < last; i += 3) {
			const a = 3 * indices[i];
			const b = 3 * indices[i + 1];
			const c = 3 * indices[i + 2];
			const ax = positions[a];
			const ay = positions[a + 1];
			const az = positions[a + 2];
			const ux = positions[b] - ax;
			const uy = positions[b + 1] - ay;
			const uz = positions[b + 2] - az;
			const vx = positions[c] - ax;
			const vy = positions[c + 1] - ay;
			const vz = positions[c + 2] - az;
			const px = dy * vz - dz * vy;
			const py = dz * vx - dx * vz;
			const pz = dx * vy - dy * vx;
			const side = ux * px + uy * py + uz * pz;
			if (side === 0 || (cull === 2 && side < 0) || (cull === 1 && side > 0)) {
				continue;
			}
			const sx = ox - ax;
			const sy = oy - ay;
			const sz = oz - az;
			const u = (sx * px + sy * py + sz * pz) / side;
			if (!(u >= 0 && u <= 1)) {
				continue;
			}
			const qx = sy * uz - sz * uy;
			const qy = sz * ux - sx * uz;
			const qz = sx * uy - sy * ux;
			const v = (dx * qx + dy * qy + dz * qz) / side;
			if (!(v >= 0 && u + v <= 1)) {
				continue;
			}
			const distance = (vx * qx + vy * qy + vz * qz) / side;
			if (distance < start || distance >= closest) {
				continue;
			}
			const hit = { distance, corners: [a / 3, b / 3, c / 3], weights: [1 - u - v, u, v] };
			if (all) {
				hits.push(hit);
			} else {
				closest = distance;
				hits[0] = hit;
			}
		}
	}
	return hits;
}

/**
 * Finds where a line of the world meets a part of an object. at is the place of its matrix in worlds or negative. A matrix
 * without depth has no inverse, then the corners are moved into the world and not the line into the mesh.
 */
export function hitInstance(mesh, boxes, worlds, at, submesh, ray, cull, all = false) {
	const inverted = inverse(worlds, at);
	if (inverted !== null) {
		return hitTriangles(mesh, boxes, submesh, moveRay(ray, inverted), ray.start, cull, all);
	}
	const positions = new Float32Array(mesh.positions.length);
	for (let i = 0; i < positions.length; i += 3) {
		positions.set(movePoint(worlds, at, mesh.positions[i], mesh.positions[i + 1], mesh.positions[i + 2]), i);
	}
	const moved = { positions, indices: mesh.indices, ranges: mesh.ranges };
	return hitTriangles(moved, createBoxes(moved), submesh, ray, ray.start, cull, all);
}

/**
 * Puts hits into the order in which the eye sees them: what is on top comes first. A hit has a distance, solid, and order, which is
 * its place among everything that was drawn. Between two solid things the one that was drawn last covers the others.
 */
export function sortHits(hits) {
	const result = [];
	let clear = [];
	const flush = () => {
		result.push(...clear.sort((a, b) => b.order - a.order || a.distance - b.distance));
		clear = [];
	};
	for (const hit of [...hits].sort((a, b) => a.distance - b.distance)) {
		if (hit.solid) {
			flush();
			result.push(hit);
		} else {
			clear.push(hit);
		}
	}
	flush();
	return result;
}
