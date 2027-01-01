// Reads the binary answers of the scene viewer. This file knows nothing about the page.
//
// An answer is a start (magic number and version) and then sections: kind, length, content, zeros up to a multiple of 8.
// All numbers are little endian, and every content starts at a multiple of 8, so the arrays here are views into the answer
// and not copies.

const magic = 0x56535241;
const version = 1;

const Kind = Object.freeze({
	header: 1, parents: 2, flags: 3, nameOffsets: 4, names: 5, worlds: 6, instances: 7, instanceLightmaps: 8, instanceColors: 9,
	classOffsets: 10, classes: 11, instanceFlags: 12, mesh: 20, meshProblem: 21, texture: 30, textureProblem: 31,
});

/** An answer that this script cannot read. `kind` is 'version' when the page is older or newer than the program, else 'damaged'. */
export class FormatError extends Error {
	constructor(message, kind = 'damaged') {
		super(message);
		this.name = 'FormatError';
		this.kind = kind;
	}
}

/**
 * Reads Scene.bin.
 *
 * worlds has 12 numbers for each object, instances 2, instanceLightmaps 4, instanceColors 4 and instanceFlags 1 for each instance.
 * A flag is 1 for a version with less detail and 2 for something that only casts a shadow, so there is something better at the same place.
 */
export function parseScene(buffer) {
	const sections = new Map();
	for (const { kind, start, length } of readSections(buffer)) {
		sections.set(kind, { start, length });
	}
	const section = (kind, type, count) => {
		const found = sections.get(kind) ?? fail(`section ${kind} is missing`);
		const length = found.length / type.BYTES_PER_ELEMENT;
		if (!Number.isInteger(length) || (count !== undefined && length !== count)) {
			fail(`section ${kind} has ${found.length} bytes`);
		}
		return new type(buffer, found.start, length);
	};

	const header = JSON.parse(new TextDecoder().decode(section(Kind.header, Uint8Array)));
	const parents = section(Kind.parents, Int32Array);
	const count = parents.length;
	for (let i = 0; i < count; i++) {
		if (parents[i] < -1 || parents[i] >= i) {
			fail(`object ${i} comes before its parent`);
		}
	}
	const instances = section(Kind.instances, Int32Array);
	const instanceCount = instances.length / 2;

	const nameOffsets = section(Kind.nameOffsets, Uint32Array, count + 1);
	const nameBytes = section(Kind.names, Uint8Array, nameOffsets[count]);
	const names = new Array(count);
	const decoder = new TextDecoder();
	const classOffsets = section(Kind.classOffsets, Uint32Array, count + 1);
	const classes = section(Kind.classes, Uint16Array, classOffsets[count]);

	return {
		header,
		count,
		parents,
		flags: section(Kind.flags, Uint8Array, count),
		name: i => names[i] ??= decoder.decode(nameBytes.subarray(nameOffsets[i], nameOffsets[i + 1])),
		worlds: section(Kind.worlds, Float32Array, 12 * count),
		instances,
		instanceLightmaps: section(Kind.instanceLightmaps, Float32Array, 4 * instanceCount),
		instanceColors: section(Kind.instanceColors, Uint8Array, 4 * instanceCount),
		instanceFlags: section(Kind.instanceFlags, Uint8Array, instanceCount),
		classesOf: i => Array.from(classes.subarray(classOffsets[i], classOffsets[i + 1]), number => header.classes[number]),
		groups: header.groups.map(group => readGroup(group, instanceCount)),
	};
}

function readGroup([mesh, first, count, shown, lightmap, mirrored, order, ...pairs], instanceCount) {
	if (first < 0 || shown > count || first + count > instanceCount) {
		fail(`a group has instances from ${first}, but there are only ${instanceCount}`);
	}
	const parts = [];
	for (let i = 0; i < pairs.length; i += 2) {
		parts.push({ submesh: pairs[i], material: pairs[i + 1] });
	}
	return { mesh, first, count, shown, lightmap, mirrored: mirrored === 1, order, parts };
}

/** Reads Geometry.bin. ranges has the first index and the count of each submesh. What a mesh does not have is null. */
export function parseGeometry(buffer) {
	const meshes = [];
	const problems = [];
	for (const { kind, start, length } of readSections(buffer)) {
		if (kind === Kind.mesh) {
			meshes.push(readMesh(reader(buffer, start, length)));
		} else if (kind === Kind.meshProblem) {
			problems.push(readProblem(buffer, start, length));
		}
	}
	return { meshes, problems };
}

function readMesh(take) {
	const [id, vertices, indexCount, submeshes, flags] = take(Int32Array, 6);
	const optional = (flag, type, count) => flags & flag ? take(type, count) : null;
	return {
		id,
		vertices,
		box: take(Float32Array, 6),
		ranges: take(Int32Array, 2 * submeshes),
		uvDensity: take(Float32Array, submeshes),
		positions: take(Float32Array, 3 * vertices),
		normals: optional(1, Int8Array, 4 * vertices),
		uv0: optional(2, Float32Array, 2 * vertices),
		uv1: optional(4, Float32Array, 2 * vertices),
		colors: optional(8, Uint8Array, 4 * vertices),
		indices: take(flags & 16 ? Uint32Array : Uint16Array, indexCount),
	};
}

/** Reads Textures.bin. data has all levels from big to small, and best says that there is nothing bigger. */
export function parseTextures(buffer) {
	const textures = [];
	const problems = [];
	for (const { kind, start, length } of readSections(buffer)) {
		if (kind === Kind.texture) {
			const take = reader(buffer, start, length);
			const [id, code, width, height, levels, bytes, best] = take(Int32Array, 8);
			textures.push({ id, code, width, height, levels, best: best === 1, data: take(Uint8Array, bytes) });
		} else if (kind === Kind.textureProblem) {
			problems.push(readProblem(buffer, start, length));
		}
	}
	return { textures, problems };
}

function readProblem(buffer, start, length) {
	const take = reader(buffer, start, length);
	const [id] = take(Int32Array, 1);
	return { id, reason: new TextDecoder().decode(take(Uint8Array, length - 4)) };
}

/** Takes one array after the other out of a section. Each one starts at a multiple of 4. */
function reader(buffer, start, length) {
	const end = start + length;
	let at = start;
	return (type, count) => {
		const next = at + count * type.BYTES_PER_ELEMENT;
		if (!(count >= 0) || next > end) {
			fail('a section is too short');
		}
		const result = new type(buffer, at, count);
		at = (next + 3) & ~3;
		return result;
	};
}

function* readSections(buffer) {
	const view = new DataView(buffer);
	if (buffer.byteLength < 8 || view.getInt32(0, true) !== magic) {
		fail('this is not an answer of the scene viewer');
	}
	if (view.getInt32(4, true) !== version) {
		throw new FormatError(`the answer has version ${view.getInt32(4, true)}`, 'version');
	}
	let at = 8;
	while (at < buffer.byteLength) {
		if (at + 8 > buffer.byteLength) {
			fail('the answer is cut off');
		}
		const kind = view.getInt32(at, true);
		const length = view.getInt32(at + 4, true);
		const start = at + 8;
		if (length < 0 || start + length > buffer.byteLength) {
			fail('the answer is cut off');
		}
		yield { kind, start, length };
		at = start + Math.ceil(length / 8) * 8;
	}
}

function fail(message) {
	throw new FormatError(message);
}
