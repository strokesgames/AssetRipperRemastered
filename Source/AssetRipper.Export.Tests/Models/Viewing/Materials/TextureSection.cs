namespace AssetRipper.Export.Tests.Models.Viewing.Materials;

/// <summary>
/// One section of Textures.bin as the browser sees it.
/// </summary>
/// <param name="Code">The number of the format: 1 BC1, 2 BC3, 3 BC7, 4 BC6H, 5 BC4, 6 BC5, 7 RGBA8.</param>
/// <param name="Width">The width of the biggest level.</param>
/// <param name="Height">The height of the biggest level.</param>
/// <param name="Levels">The number of levels.</param>
/// <param name="IsBest">Whether there is nothing bigger.</param>
/// <param name="Data">The levels.</param>
/// <param name="Problem">The reason why there is no picture, else null.</param>
internal sealed record class TextureSection(int Code, int Width, int Height, int Levels, bool IsBest, byte[] Data, string? Problem)
{
	/// <summary>
	/// The format, the size, and whether there is nothing bigger.
	/// </summary>
	public (int Code, int Width, int Height, int Levels, bool IsBest) Shape => (Code, Width, Height, Levels, IsBest);
}
