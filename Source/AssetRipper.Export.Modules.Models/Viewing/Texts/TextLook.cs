using System.Numerics;

namespace AssetRipper.Export.Modules.Models.Viewing.Texts;

/// <summary>
/// What the material of a text has besides the color, the picture and the blending that every material has.
/// </summary>
/// <remarks>
/// <para>
/// The color of the face is <see cref="ViewerMaterial.Color"/>, and the picture of the font is <see cref="ViewerMaterial.Texture"/>.
/// </para>
/// <para>
/// All widths are differences of the value in the picture, so 0.5 is the whole way from the edge to the farthest place that the picture knows.
/// Only the outline of <see cref="TextPicture.Cover"/> has its width in pixels of the picture.
/// The server has already multiplied them with everything that the shader multiplies them with. The page needs no name of a property.
/// </para>
/// </remarks>
public sealed record class TextLook
{
	/// <summary>
	/// What the pixels of the picture are. All other values count for <see cref="TextPicture.Distance"/>, and the slope and the outline also for <see cref="TextPicture.Cover"/>.
	/// </summary>
	public TextPicture Picture { get; init; }

	/// <summary>
	/// By how much the value in the picture changes from one pixel of it to the next one. 1 for <see cref="TextPicture.Cover"/> means hard pixels.
	/// </summary>
	public float Slope { get; init; } = 0.1f;

	/// <summary>
	/// The width and height of the picture in pixels, as the coordinates of the letters count them.
	/// </summary>
	public Vector2 Size { get; init; } = Vector2.One;

	/// <summary>
	/// How much wider the letters are than in the picture. Below 0 they are thinner.
	/// </summary>
	public float Weight { get; init; }

	/// <summary>
	/// The same for the vertices of bold letters, see <see cref="TextLetter.IsBold"/>.
	/// </summary>
	public float BoldWeight { get; init; }

	/// <summary>
	/// The width of the soft edge in addition to the one pixel of the screen that every edge has.
	/// </summary>
	public float Softness { get; init; }

	/// <summary>
	/// The width of the line around the letters. 0 when there is none. One half of it is inside, but all of it is outside around the letters of <see cref="TextPicture.Cover"/>.
	/// </summary>
	public float OutlineWidth { get; init; }

	/// <summary>
	/// The color of the line around the letters.
	/// </summary>
	public Vector4 OutlineColor { get; init; }

	/// <summary>
	/// The shadow of the letters, or null when it is switched off.
	/// </summary>
	public TextShadow? Shadow { get; init; }
}

/// <summary>
/// A second picture of the letters behind the first one.
/// </summary>
/// <param name="Color">Its color.</param>
/// <param name="Offset">What to add to the coordinates in the picture, as a part of the whole picture.</param>
/// <param name="Weight">How much wider it is than the letters in the picture.</param>
/// <param name="Softness">The width of its soft edge.</param>
/// <param name="IsInner">Whether it falls from the edge into the letters.</param>
public sealed record class TextShadow(Vector4 Color, Vector2 Offset, float Weight, float Softness, bool IsInner);
