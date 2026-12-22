namespace AssetRipper.Export.Modules.Models.Characters;

/// <summary>
/// One blend shape of a mesh, as Unity shows it in the inspector: one slider, with one or more frames.
/// </summary>
/// <param name="Name">The name of the shape.</param>
/// <param name="NameHash">The CRC32 of <paramref name="Name"/>. The curve of a clip has only this number.</param>
/// <param name="FrameWeights">The slider position of every frame, from the lowest to the highest. Usually one frame at 100.</param>
internal sealed record class BlendShapeChannel(string Name, uint NameHash, IReadOnlyList<float> FrameWeights);
