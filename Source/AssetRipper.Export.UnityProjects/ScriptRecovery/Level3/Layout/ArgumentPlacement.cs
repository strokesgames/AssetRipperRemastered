using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;

/// <summary>
/// How an argument is passed.
/// </summary>
/// <param name="Type">The type of the argument.</param>
/// <param name="Pieces">
/// The parts of the value, or the single address if <paramref name="IsIndirect"/> is true. A value that is not a structure has one.
/// </param>
/// <param name="IsIndirect">Whether the caller passes the address of a copy, as Microsoft's convention does for large structures.</param>
internal sealed record ArgumentPlacement(ManagedType Type, ImmutableArray<PlacedPiece> Pieces, bool IsIndirect);
