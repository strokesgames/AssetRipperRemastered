using System.Numerics;

namespace AssetRipper.Export.Modules.Models.Viewing.Texts;

/// <summary>
/// One letter, symbol or line of a text at its place. It is four corners: bottom left, top left, top right, bottom right.
/// </summary>
/// <remarks>
/// This is the border between the layout and the mesh, and what the tests compare with the vertices that Unity makes.
/// </remarks>
/// <param name="Index">The number of the character in the string, or -1 for a line under or through the letters.</param>
/// <param name="Part">The number of the picture and material in <see cref="TextGeometry"/>. Letters of another font have another one.</param>
/// <param name="BottomLeft">The corner in the space of the object.</param>
/// <param name="TopLeft">The corner in the space of the object.</param>
/// <param name="TopRight">The corner in the space of the object.</param>
/// <param name="BottomRight">The corner in the space of the object.</param>
/// <param name="Picture">Left, bottom, right and top in the picture, from 0 to 1, with the edge that the distance needs.</param>
/// <param name="Colors">The colors of the corners in the same order.</param>
/// <param name="IsBold">Whether the shader makes it wider.</param>
internal readonly record struct TextLetter(
	int Index,
	int Part,
	Vector3 BottomLeft,
	Vector3 TopLeft,
	Vector3 TopRight,
	Vector3 BottomRight,
	Vector4 Picture,
	TextColors Colors,
	bool IsBold);

/// <summary>
/// The colors of the corners of a letter, as the game stores them.
/// </summary>
/// <param name="BottomLeft">The color of this corner.</param>
/// <param name="TopLeft">The color of this corner.</param>
/// <param name="TopRight">The color of this corner.</param>
/// <param name="BottomRight">The color of this corner.</param>
internal readonly record struct TextColors(Vector4 BottomLeft, Vector4 TopLeft, Vector4 TopRight, Vector4 BottomRight);
