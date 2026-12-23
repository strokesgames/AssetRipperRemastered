using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// Code that belongs to a method although it is a function of its own in the image.
/// </summary>
/// <remarks>
/// Several handlers can share the same code, which then means something else for each of them. So each has a copy of the code, which is
/// moved to addresses that nothing else uses.
/// </remarks>
/// <param name="Range">Where the code is in the image.</param>
/// <param name="Distance">What to add to its addresses.</param>
/// <param name="Bytes">The code.</param>
internal sealed record HandlerPart(CodeRange Range, ulong Distance, ImmutableArray<byte> Bytes);
