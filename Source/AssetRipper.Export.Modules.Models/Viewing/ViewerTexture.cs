using AssetRipper.Export.Modules.Models.Viewing.Texts;
using AssetRipper.SourceGenerated.Classes.ClassID_189;

namespace AssetRipper.Export.Modules.Models.Viewing;

/// <summary>
/// One picture that the browser can ask for.
/// </summary>
/// <param name="Texture">The texture. It compares by reference.</param>
/// <param name="Layer">The layer of a texture array, else 0.</param>
/// <param name="IsLightmap">Whether the scene uses it as a light map, so its colors are light.</param>
public readonly record struct ViewerTexture(IImageTexture Texture, int Layer, bool IsLightmap)
{
	/// <summary>
	/// The letters that the game puts into <see cref="Texture"/> while it runs, or null when the pixels are in the files.
	/// </summary>
	public LetterPicture? Letters { get; init; }
}

/// <summary>
/// What the browser knows about a texture before it asks for the picture.
/// </summary>
/// <param name="Name">The name for messages.</param>
/// <param name="Format">The format in the game, for people.</param>
/// <param name="Width">The width of the largest level.</param>
/// <param name="Height">The height of the largest level.</param>
/// <param name="Levels">The number of levels, at least 1.</param>
/// <param name="Bits">The bits per pixel as sent.</param>
/// <param name="WrapU">0 repeat, 1 clamp, 2 mirror, 3 mirror once.</param>
/// <param name="WrapV">The same for the other direction.</param>
/// <param name="IsPoint">Whether pixels stay sharp.</param>
/// <param name="Encoding">color, single, hdr, rgbm or dldr.</param>
public readonly record struct ViewerTextureInfo(string Name, string Format, int Width, int Height, int Levels, int Bits, int WrapU, int WrapV, bool IsPoint, string Encoding);
