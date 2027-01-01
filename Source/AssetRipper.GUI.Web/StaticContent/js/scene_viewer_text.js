// The letters of texts: what their materials have in the description, and the part of the program that draws them.
//
// material.text is missing for everything that is not a text. Else it has:
// picture    'distance': alpha (or red) of the picture is the distance to the edge, 0.5 is the edge and more is inside.
//            'cover': the same channel says how much of the pixel is covered. 'color': the picture has colors.
// size       the width and height of the picture in pixels
// slope      by how much the value changes from one pixel of the picture to the next one. With 1 and 'cover', the letters are made of hard
//            pixels, and these stay sharp from close up.
// weights    how much wider ordinary and bold letters are. The x of the second coordinate of a vertex chooses between them.
// softness   the width of the soft edge, in addition to one pixel of the screen
// outline    { color, width }, or missing. One half of the width is inside of the letter. With 'cover', all of it is outside, and the width is
//            in pixels of the picture.
// shadow     { color, offset, weight, softness, inner }, or missing. offset is a part of the whole picture, and it is added to the place in it.
//            weight is for ordinary letters, and the shadow of bold ones is as much wider as these are.
// All widths are differences of the value in the picture. Texts have colors in their vertices, and these always count.

/** Letters that are thinner than this from one pixel of the screen to the next one have a hard edge. */
const smallestStep = 1e-5;
/** Without blending, what the letters cover less than this is a hole. */
const halfCovered = 0.5;

/**
 * The pictures of letters have so many pixels for each one of the screen, when the game has them. The thin parts of small letters are only
 * in the picture in its full size: in a small version of it, the distance to their edge is mixed with the one of the empty places beside them.
 */
export const letterDetail = 4;

/** The line around hard pixels looks at so many places in each direction and one more. */
const mostSteps = 8;

const pictures = { distance: 0, cover: 1, color: 2 };

/** Whether a material of the description draws letters. */
export const isText = material => material.text !== undefined;

/**
 * Whether a scene is a picture made of sprites, which only lie on each other when somebody looks from the front. In all others,
 * sprites and texts stand between ordinary objects. Texts are in scenes of both kinds.
 */
export function isFlatScene({ groups, header }) {
	const isLetters = ({ parts = [] }) => parts.some(({ material }) => material >= 0 && isText(header.materials[material]));
	const count = groups.filter(group => !isLetters(group)).reduce((sum, group) => {
		sum[group.order > 0 ? 'sprites' : 'others'] += group.shown;
		return sum;
	}, { sprites: 0, others: 0 });
	return count.sprites > count.others;
}

/**
 * Changes a material that draws letters, so that it never fills the whole area of them. The rest of the renderer only sees something with
 * clear parts.
 */
export function readTextMaterial(material) {
	const { blended, cutoff } = material;
	// The place in the picture is exact already. A shader without blending has to cut its letters out, and how is only in its code.
	return { ...material, st: [1, 1, 0, 0], cutout: !blended, cutoff: blended ? cutoff : Math.max(cutoff, halfCovered), hasClearParts: true };
}

/** Sets what the program needs for the letters of one material. */
export function setLetters(gl, uniforms, { picture, size, slope, weights, softness, outline, shadow }) {
	gl.uniform1i(uniforms.uLetterPicture, pictures[picture] ?? pictures.color);
	gl.uniform2fv(uniforms.uLetterSize, size);
	gl.uniform1f(uniforms.uLetterSlope, slope);
	gl.uniform2fv(uniforms.uLetterWeights, weights);
	gl.uniform1f(uniforms.uLetterSoftness, softness);
	gl.uniform1f(uniforms.uOutlineWidth, outline?.width ?? 0);
	gl.uniform4fv(uniforms.uOutlineColor, outline?.color ?? [0, 0, 0, 0]);
	gl.uniform4fv(uniforms.uShadowColor, shadow?.color ?? [0, 0, 0, 0]);
	gl.uniform2fv(uniforms.uShadowOffset, shadow?.offset ?? [0, 0]);
	gl.uniform1f(uniforms.uShadowWeight, shadow?.weight ?? 0);
	gl.uniform1f(uniforms.uShadowSoftness, shadow?.softness ?? 0);
	gl.uniform1i(uniforms.uShadowInner, shadow?.inner ? 1 : 0);
}

/**
 * The color of a letter at one pixel of the screen, for the program with LETTERS. It needs uPicture, uSingle, uLightPicture, uColor, vUv,
 * vColor (which is light here) and toLight.
 *
 * It looks at four places of the pixel, because letters far away are smaller than the pixels, and then one place would flicker.
 */
export const letterShader = `
uniform int uLetterPicture;
uniform vec2 uLetterSize;
uniform float uLetterSlope;
uniform vec2 uLetterWeights;
uniform float uLetterSoftness;
uniform float uOutlineWidth;
uniform vec4 uOutlineColor;
uniform vec4 uShadowColor;
uniform vec2 uShadowOffset;
uniform float uShadowWeight;
uniform float uShadowSoftness;
uniform bool uShadowInner;
in float vBold;

float letterValue(vec2 uv) {
	vec4 found = texture(uPicture, uv);
	return uSingle ? found.r : found.a;
}

/** How much of a place is inside, when the value there is so much above the edge and changes so much from one place to the next one. */
float covered(float value, float change) {
	return clamp(value / change + 0.5, 0.0, 1.0);
}

/** How much of an area is covered by pixels that are either in the letter or not. size is the one of the area as a part of the picture. */
float hardValue(vec2 uv, vec2 size) {
	vec2 count = vec2(textureSize(uPicture, 0));
	vec2 place = uv * count;
	// The nearest corner of four pixels, and how much of the area is on its right side and above it.
	vec2 corner = floor(place + 0.5);
	vec2 part = clamp((place - corner) / clamp(size * count, 1e-4, 1.0) + 0.5, 0.0, 1.0);
	ivec2 last = ivec2(count) - 1;
	ivec2 high = clamp(ivec2(corner), ivec2(0), last);
	ivec2 low = clamp(ivec2(corner) - 1, ivec2(0), last);
	vec4 below = mix(texelFetch(uPicture, low, 0), texelFetch(uPicture, ivec2(high.x, low.y), 0), part.x);
	vec4 above = mix(texelFetch(uPicture, ivec2(low.x, high.y), 0), texelFetch(uPicture, high, 0), part.x);
	vec4 found = mix(below, above, part.y);
	return uSingle ? found.r : found.a;
}

/** Whether there is something of a letter in a square around a place, which makes the line around hard pixels. */
float nearValue(vec2 uv) {
	vec2 reach = uOutlineWidth / uLetterSize;
	int count = clamp(int(ceil(uOutlineWidth * 0.75)), 2, ${mostSteps});
	float found = 0.0;
	for (int i = 0; i <= count * (count + 2); i++) {
		found = max(found, letterValue(uv + reach * (vec2(i % (count + 1), i / (count + 1)) * 2.0 / float(count) - 1.0)));
	}
	return found;
}

vec4 premultiplied(vec4 color) {
	return vec4(color.rgb * color.a, color.a);
}

/** The color of a small area as an amount of light, multiplied with its alpha. The alpha of the vertices is not in it yet. */
vec4 letterAt(vec2 uv, float change, vec2 size) {
	if (uLetterPicture == ${pictures.color}) {
		vec4 found = texture(uPicture, uv);
		vec3 light = uLightPicture ? found.rgb : toLight(found.rgb);
		return premultiplied(vec4(light * toLight(uColor.rgb) * vColor.rgb, found.a * uColor.a));
	}
	vec4 face = premultiplied(vec4(toLight(uColor.rgb) * vColor.rgb, uColor.a));
	if (uLetterPicture == ${pictures.cover}) {
		float inside = uLetterSlope >= 1.0 ? hardValue(uv, size) : letterValue(uv);
		float line = uOutlineWidth > 0.0 ? max(nearValue(uv) - inside, 0.0) : 0.0;
		return face * inside + premultiplied(vec4(toLight(uOutlineColor.rgb), uOutlineColor.a)) * line;
	}
	float bold = (uLetterWeights.y - uLetterWeights.x) * vBold - 0.5;
	float value = letterValue(uv) + uLetterWeights.x + bold;
	float inside = covered(value - uOutlineWidth * 0.5, change + uLetterSoftness);
	float all = covered(value + uOutlineWidth * 0.5, change + uLetterSoftness);
	vec4 result = face * inside + premultiplied(vec4(toLight(uOutlineColor.rgb), uOutlineColor.a)) * (all - inside);
	if (uShadowColor.a > 0.0) {
		float shadow = covered(letterValue(uv + uShadowOffset) + uShadowWeight + bold, change + uShadowSoftness);
		shadow = uShadowInner ? (1.0 - shadow) * inside : shadow;
		result += premultiplied(vec4(toLight(uShadowColor.rgb), uShadowColor.a)) * shadow * (1.0 - result.a);
	}
	return result;
}

/** The color without the alpha in it, as a color and not as light, like the ones of a picture. */
vec4 letter() {
	vec2 right = dFdx(vUv);
	vec2 up = dFdy(vUv);
	float change = max(uLetterSlope * length(vec4(right, up) * uLetterSize.xyxy) * 0.5, ${smallestStep.toFixed(5)});
	vec2 size = vec2(length(vec2(right.x, up.x)), length(vec2(right.y, up.y))) * 0.5;
	vec4 sum = letterAt(vUv + right * 0.125 + up * 0.375, change, size) + letterAt(vUv - right * 0.375 + up * 0.125, change, size)
		+ letterAt(vUv - right * 0.125 - up * 0.375, change, size) + letterAt(vUv + right * 0.375 - up * 0.125, change, size);
	vec3 light = max(sum.rgb / max(sum.a, 1e-6), 0.0);
	return vec4(uLinear ? pow(light, vec3(1.0 / 2.2)) : light, sum.a * 0.25 * vColor.a);
}
`;
