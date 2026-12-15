namespace AssetRipper.ShaderDecompiler.Blobs;

/// <summary>
/// A texture bound to a sub-program.
/// </summary>
/// <param name="Name">The texture property name.</param>
/// <param name="Index">The texture register (t#).</param>
/// <param name="SamplerIndex">The sampler register (s#) that samples it, or -1 when it has none.</param>
/// <param name="IsMultisampled">Whether the texture is multisampled.</param>
/// <param name="Dimension">The texture dimension (TextureDimension: 2 = 2D, 3 = 3D, 4 = Cube, 5 = 2DArray, 6 = CubeArray).</param>
internal sealed record class TextureParameter(string Name, int Index, int SamplerIndex, bool IsMultisampled, int Dimension);
