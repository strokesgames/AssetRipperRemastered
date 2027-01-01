// The programs for the graphics card.
//
// They do not copy a shader of the game. They show the picture and the color of a material in one of three kinds of light.
// They write amounts of light for a linear game, and the last one turns the finished picture into colors for the page.
// Defines make variants: GAME_LIGHT, CUTOUT (parts of a picture are holes) and MARK (the shape of the selected object).
// LETTERS is for texts, see scene_viewer_text.js.

import { lampsInCells, lampsPerRow, noLamp } from './scene_viewer_lights.js';
import { letterShader } from './scene_viewer_text.js';

/** One row of the texture with the instances has so many of them, and each one has five colors: matrix, place in the light map, color. */
export const instancesPerRow = 400;
export const colorsPerInstance = 5;
/** The same for the lamps of the instances and of the cells. Each one has two colors with four numbers of lamps. */
export const lampInstancesPerRow = 1024;

export const vertexShader = `
layout(location = 0) in vec3 aPlace;
layout(location = 1) in vec4 aNormal;
layout(location = 2) in vec2 aUv;
layout(location = 3) in vec2 aLightmapUv;
layout(location = 4) in vec4 aColor;
layout(location = 5) in uint aInstance;

uniform highp sampler2D uInstances;
uniform mat4 uView;
uniform vec4 uTiling;
uniform bool uVertexColors;

out vec3 vPlace;
out vec3 vNormal;
out vec2 vUv;
out vec4 vColor;

#ifdef LETTERS
uniform bool uLinear;
/** 1 for a bold letter, else 0. */
out float vBold;
#endif

#ifdef GAME_LIGHT
uniform highp usampler2D uInstanceLamps;
uniform vec3 uBoxStart;
uniform vec3 uBoxScale;
out vec2 vLightmapUv;
/** The place in the box of the mesh, from 0 to 1. */
out vec3 vInBox;
flat out uvec4 vLamps0;
flat out uvec4 vLamps1;
#endif

void main() {
	int number = int(aInstance);
	ivec2 at = ivec2((number % ${instancesPerRow}) * ${colorsPerInstance}, number / ${instancesPerRow});
	vec4 x = texelFetch(uInstances, at, 0);
	vec4 y = texelFetch(uInstances, at + ivec2(1, 0), 0);
	vec4 z = texelFetch(uInstances, at + ivec2(2, 0), 0);
	vec4 place = vec4(aPlace, 1.0);
	vPlace = vec3(dot(x, place), dot(y, place), dot(z, place));

	// The cross products of the columns turn a normal the right way, also when the object is stretched. The sign is for mirrored objects.
	vec3 a = vec3(x.x, y.x, z.x);
	vec3 b = vec3(x.y, y.y, z.y);
	vec3 c = vec3(x.z, y.z, z.z);
	vNormal = mat3(cross(b, c), cross(c, a), cross(a, b)) * aNormal.xyz * (dot(a, cross(b, c)) < 0.0 ? -1.0 : 1.0);

	vUv = aUv * uTiling.xy + uTiling.zw;
	vColor = texelFetch(uInstances, at + ivec2(4, 0), 0);
	if (uVertexColors) {
		vColor *= aColor;
	}
#ifdef LETTERS
	vBold = aLightmapUv.x;
	// Between the corners of a letter, the game mixes light and not colors.
	vColor.rgb = uLinear ? pow(max(vColor.rgb, 0.0), vec3(2.2)) : vColor.rgb;
#endif
#ifdef GAME_LIGHT
	vec4 lightmap = texelFetch(uInstances, at + ivec2(3, 0), 0);
	vLightmapUv = aLightmapUv * lightmap.xy + lightmap.zw;
	ivec2 lamps = ivec2((number % ${lampInstancesPerRow}) * 2, number / ${lampInstancesPerRow});
	vLamps0 = texelFetch(uInstanceLamps, lamps, 0);
	vLamps1 = texelFetch(uInstanceLamps, lamps + ivec2(1, 0), 0);
	vInBox = (aPlace - uBoxStart) * uBoxScale;
#endif
	gl_Position = uView * vec4(vPlace, 1.0);
}`;

export const fragmentShader = `
uniform sampler2D uPicture;
uniform bool uSingle;
uniform bool uLightPicture;
uniform vec4 uColor;
uniform float uCutoff;
uniform bool uLinear;
uniform bool uUnlit;
uniform bool uPremultiply;
uniform vec3 uEye;
uniform vec3 uForward;
uniform bool uFlat;
uniform int uFog;
uniform vec3 uFogColor;
uniform vec3 uFogRange;

in vec3 vPlace;
in vec3 vNormal;
in vec2 vUv;
in vec4 vColor;
out vec4 oColor;

vec3 toLight(vec3 color) {
	return uLinear ? pow(max(color, 0.0), vec3(2.2)) : color;
}

/** Up to 0.8 as it is, above that it comes closer and closer to 1. */
vec3 limit(vec3 color) {
	return mix(color, 1.0 - 0.2 * exp(4.0 - 5.0 * color), step(0.8, color));
}

#ifdef LETTERS
${letterShader}
#endif

#ifdef GAME_LIGHT
uniform vec3 uSky;
uniform vec3 uEquator;
uniform vec3 uGround;
uniform vec3 uSunDirections[2];
uniform vec3 uSunColors[2];
uniform highp sampler2D uLamps;
uniform highp usampler2D uCellLamps;
uniform bool uInverseSquare;
/** The shader of the game takes no light from lamps, only from a light map. */
uniform bool uOnlyBaked;
uniform sampler2D uLightmap;
uniform int uLightmapKind;
in vec2 vLightmapUv;
in vec3 vInBox;
flat in uvec4 vLamps0;
flat in uvec4 vLamps1;

vec3 baked() {
	vec4 color = texture(uLightmap, vLightmapUv);
	if (uLightmapKind == 1) {
		return color.rgb;
	}
	if (uLightmapKind == 2) {
		return uLinear ? toLight(color.rgb) * 34.493242 * pow(color.a, 2.2) : color.rgb * 5.0 * color.a;
	}
	return toLight(color.rgb) * (uLinear ? 4.594794 : 2.0);
}

vec3 lamp(uint number, vec3 normal) {
	ivec2 at = ivec2(int(number % ${lampsPerRow}u) * 4, int(number / ${lampsPerRow}u));
	vec4 place = texelFetch(uLamps, at, 0);
	vec3 toLamp = place.xyz - vPlace;
	float square = dot(toLamp, toLamp);
	float part = square / (place.w * place.w);
	if (part >= 1.0) {
		return vec3(0.0);
	}
	vec4 color = texelFetch(uLamps, at + ivec2(1, 0), 0);
	toLamp *= inversesqrt(max(square, 1e-8));
	float strength = max(dot(normal, toLamp), 0.0);
	if (uInverseSquare) {
		float end = 1.0 - part * part;
		strength *= end * end / max(square, 0.01);
	} else {
		strength *= min(5.0 - 5.0 * sqrt(part), 1.0) / (1.0 + 25.0 * part);
	}
	if (color.w > 0.0) {
		vec4 cone = texelFetch(uLamps, at + ivec2(2, 0), 0);
		float edge = clamp(cone.w * -dot(cone.xyz, toLamp) + texelFetch(uLamps, at + ivec2(3, 0), 0).x, 0.0, 1.0);
		strength *= edge * edge;
	}
	return color.rgb * strength;
}

vec3 light(vec3 normal, vec3 toEye) {
	if (uOnlyBaked) {
		return uLightmapKind > 0 ? baked() : vec3(1.0);
	}
	vec3 sum = uLightmapKind > 0 ? baked() : max(normal.y > 0.0 ? mix(uEquator, uSky, normal.y) : mix(uEquator, uGround, -normal.y), 0.05);
	for (int i = 0; i < 2; i++) {
		sum += uSunColors[i] * max(-dot(normal, uSunDirections[i]), 0.0);
	}
	uvec4 lamps0 = vLamps0;
	uvec4 lamps1 = vLamps1;
	if (lamps0.x == ${lampsInCells}u) {
		ivec3 counts = ivec3(lamps0.yzw);
		ivec3 cell = clamp(ivec3(vInBox * vec3(counts)), ivec3(0), counts - 1);
		int place = int(lamps1.x) + int(lamps1.y) * 65536 + cell.x + counts.x * (cell.y + counts.y * cell.z);
		ivec2 at = ivec2((place % ${lampInstancesPerRow}) * 2, place / ${lampInstancesPerRow});
		lamps0 = texelFetch(uCellLamps, at, 0);
		lamps1 = texelFetch(uCellLamps, at + ivec2(1, 0), 0);
	}
	for (int i = 0; i < 8; i++) {
		uint number = i < 4 ? lamps0[i] : lamps1[i - 4];
		if (number == ${noLamp}u) {
			break;
		}
		sum += lamp(number, normal);
	}
	return sum;
}
#else
uniform bool uNoLight;

/** Most of it comes from above, and a little from the eye. White walls still have a shape in it. */
vec3 light(vec3 normal, vec3 toEye) {
	return uNoLight ? vec3(1.0) : vec3(mix(0.3, 0.55, normal.y * 0.5 + 0.5) + 0.3 * max(dot(normal, toEye), 0.0));
}
#endif

float fog() {
	float far = distance(vPlace, uEye);
	if (uFog == 1) {
		return clamp((uFogRange.z - far) / max(uFogRange.z - uFogRange.y, 1e-4), 0.0, 1.0);
	}
	float thick = far * uFogRange.x;
	return exp(uFog == 2 ? -thick : -thick * thick);
}

void main() {
#ifdef LETTERS
	vec4 color = letter();
#else
	vec4 color = texture(uPicture, vUv);
	if (uSingle) {
		color = vec4(color.rrr, 1.0);
	}
	if (uLightPicture) {
		// The pixels are amounts of light already, and everything else here is a color.
		color.rgb = pow(max(color.rgb, 0.0), vec3(1.0 / 2.2));
	}
	color *= uColor * vColor;
#endif
#ifdef CUTOUT
	if (color.a < uCutoff) {
		discard;
	}
#endif
	vec3 toEye = uFlat ? -uForward : normalize(uEye - vPlace);
	vec3 normal = vNormal;
	if (dot(normal, normal) > 0.0) {
		normal = normalize(gl_FrontFacing ? normal : -normal);
	} else {
		normal = normalize(cross(dFdx(vPlace), dFdy(vPlace)));
		normal = dot(normal, toEye) < 0.0 ? -normal : normal;
	}
#ifdef MARK
	// Two numbers are enough for a direction: the sphere is unfolded into a square. The lines on the object are where it changes.
	vec2 square = normal.xy / (abs(normal.x) + abs(normal.y) + abs(normal.z));
	oColor = vec4(1.0, 1.0, (normal.z < 0.0 ? (1.0 - abs(square.yx)) * mix(vec2(-1.0), vec2(1.0), step(0.0, square)) : square) * 0.5 + 0.5);
#else
	vec3 result = toLight(color.rgb);
#ifndef GAME_LIGHT
	if (!uUnlit && !uNoLight) {
#else
	if (!uUnlit) {
#endif
		result *= light(normal, toEye);
#ifdef GAME_LIGHT
		result = uOnlyBaked ? min(result, 1.0) : limit(result);
#else
		result = limit(result);
#endif
	}
	if (uFog > 0) {
		result = mix(uFogColor, result, fog());
	}
	oColor = vec4(uPremultiply ? result * color.a : result, color.a);
#endif
}`;

/** Draws one point with the color that a picture has at one place. A click asks this way whether it went through a hole. */
export const probeVertexShader = `
void main() {
	gl_Position = vec4(0.0, 0.0, 0.0, 1.0);
	gl_PointSize = 1.0;
}`;

export const probeFragmentShader = `
uniform sampler2D uPicture;
uniform vec2 uUv;
out vec4 oColor;

void main() {
	oColor = textureLod(uPicture, uUv, 0.0);
}`;

/** Copies a finished picture to the page. One triangle that is larger than the picture covers all of it. */
export const showVertexShader = `
void main() {
	gl_Position = vec4(gl_VertexID == 1 ? 3.0 : -1.0, gl_VertexID == 2 ? 3.0 : -1.0, 0.0, 1.0);
}`;

export const showFragmentShader = `
uniform sampler2D uPicture;
uniform bool uLinear;
out vec4 oColor;

void main() {
	vec3 color = texelFetch(uPicture, ivec2(gl_FragCoord.xy), 0).rgb;
	oColor = vec4(uLinear ? pow(color, vec3(1.0 / 2.2)) : color, 1.0);
}`;

/**
 * Draws the mark of the selected object over the finished picture: a line around its shape, also where it is behind something, and
 * thin lines along its edges where it is seen. The color of the object stays as it is. In the middle of a selected room, the edges
 * are all that there is.
 */
export const markFragmentShader = `
uniform sampler2D uMarks;
uniform float uRatio;
out vec4 oColor;

const vec3 lineColor = vec3(1.0, 0.5, 0.0);

vec4 mark(vec2 offset) {
	return texelFetch(uMarks, clamp(ivec2(gl_FragCoord.xy + offset), ivec2(0), textureSize(uMarks, 0) - 1), 0);
}

vec3 direction(vec4 found) {
	vec2 square = found.ba * 2.0 - 1.0;
	vec3 normal = vec3(square, 1.0 - abs(square.x) - abs(square.y));
	if (normal.z < 0.0) {
		normal.xy = (1.0 - abs(normal.yx)) * mix(vec2(-1.0), vec2(1.0), step(0.0, normal.xy));
	}
	return normalize(normal);
}

void main() {
	vec4 here = mark(vec2(0.0));
	float line = 0.0;
	float shadow = 0.0;
	for (int i = 0; i < 16; i++) {
		vec2 side = vec2(cos(float(i) * 0.3926991), sin(float(i) * 0.3926991));
		line = max(line, mark(side * 2.0 * uRatio).g);
		shadow = max(shadow, mark(side * 3.0 * uRatio).g);
	}
	float outside = 1.0 - here.g;
	line *= outside;
	shadow *= outside * 0.7;

	float edge = 0.0;
	if (here.r > 0.9) {
		for (int i = 0; i < 4; i++) {
			vec2 side = i < 2 ? vec2(float(i * 2 - 1), 0.0) : vec2(0.0, float(i * 2 - 5));
			vec4 other = mark(side * uRatio);
			edge = max(edge, other.r > 0.9 ? smoothstep(0.1, 0.4, 1.0 - dot(direction(here), direction(other))) : 0.0);
		}
	}
	float inside = here.r * mix(0.06, 0.8, edge);
	float alpha = max(max(line, inside), shadow);
	oColor = vec4(shadow > max(line, inside) ? vec3(0.0) : lineColor, alpha);
}`;

/** Builds a program and finds all its uniforms. Throws what the compiler says. */
export function createProgram(gl, vertex, fragment, defines = []) {
	const program = gl.createProgram();
	const start = `#version 300 es\nprecision highp float;\nprecision highp int;\n${defines.map(name => `#define ${name}\n`).join('')}`;
	for (const [type, source] of [[gl.VERTEX_SHADER, vertex], [gl.FRAGMENT_SHADER, fragment]]) {
		const shader = gl.createShader(type);
		gl.shaderSource(shader, start + source);
		gl.compileShader(shader);
		gl.attachShader(program, shader);
		if (!gl.getShaderParameter(shader, gl.COMPILE_STATUS) && !gl.isContextLost()) {
			throw new Error(gl.getShaderInfoLog(shader));
		}
	}
	gl.linkProgram(program);
	if (!gl.getProgramParameter(program, gl.LINK_STATUS) && !gl.isContextLost()) {
		throw new Error(gl.getProgramInfoLog(program));
	}
	const uniforms = {};
	const count = gl.getProgramParameter(program, gl.ACTIVE_UNIFORMS) ?? 0;
	for (let i = 0; i < count; i++) {
		const name = gl.getActiveUniform(program, i).name;
		uniforms[name.replace('[0]', '')] = gl.getUniformLocation(program, name);
	}
	return { program, uniforms };
}
