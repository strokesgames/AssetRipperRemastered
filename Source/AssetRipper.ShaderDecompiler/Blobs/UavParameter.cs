namespace AssetRipper.ShaderDecompiler.Blobs;

/// <summary>
/// An unordered access view bound to a sub-program.
/// </summary>
/// <param name="Name">The resource name.</param>
/// <param name="Index">The register index (u#).</param>
/// <param name="OriginalIndex">The index the resource had before Unity remapped it.</param>
internal sealed record class UavParameter(string Name, int Index, int OriginalIndex);
