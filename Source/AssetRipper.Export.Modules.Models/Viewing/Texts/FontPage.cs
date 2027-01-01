using System.Numerics;

namespace AssetRipper.Export.Modules.Models.Viewing.Texts;

/// <summary>
/// One picture with letters of a font. It compares by reference.
/// </summary>
/// <param name="texture">The picture.</param>
/// <param name="size">The width and height as the letters count them. This does not count for letters from a font file.</param>
internal sealed class FontPage(ViewerTexture texture, Vector2 size)
{
	/// <summary>
	/// The picture.
	/// </summary>
	public ViewerTexture Texture { get; } = texture;

	/// <summary>
	/// The width and height in pixels. A picture with letters from a font file grows as long as somebody asks for new letters.
	/// </summary>
	public Vector2 Size => Texture.Letters is { } letters ? new Vector2(letters.Width, letters.Height) : size;
}
