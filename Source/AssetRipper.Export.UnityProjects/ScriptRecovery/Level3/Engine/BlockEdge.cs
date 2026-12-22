using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

/// <summary>
/// A way from the end of one block to the start of another.
/// </summary>
/// <param name="Target">The number of the block that comes next.</param>
/// <param name="Arguments">
/// The values of its <see cref="LiftedBlock.Parameters"/>, in the same order and with the same widths. They are terms of the block
/// that control comes from, and all are read at the same moment, after its last effect.
/// </param>
internal sealed record BlockEdge(int Target, ImmutableArray<Term> Arguments);
