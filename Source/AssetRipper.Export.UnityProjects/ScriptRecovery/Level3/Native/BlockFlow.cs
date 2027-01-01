using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// How a block ends, before it is known which values the next blocks need.
/// </summary>
/// <param name="Kind">The kind of the end.</param>
/// <param name="Value">The value that belongs to it, as in <see cref="BlockExit.Value"/>.</param>
/// <param name="Edges">Where control goes, in the order of <see cref="BlockExit.Edges"/>.</param>
internal sealed record BlockFlow(BlockExitKind Kind, Term? Value, ImmutableArray<FlowEdge> Edges)
{
	/// <summary>
	/// The ways to the handler of the block, one for each effect that can throw.
	/// </summary>
	public ImmutableArray<HandlerWay> Throws { get; init; } = [];

	/// <inheritdoc cref="BlockExit.HasNoSource"/>
	public bool HasNoSource { get; init; }

	/// <summary>
	/// All ways out of the block, first those to the handler, which is written behind everything else.
	/// </summary>
	public ImmutableArray<FlowEdge> AllEdges => Throws.IsEmpty ? Edges : [.. Throws.Select(t => t.Edge), .. Edges];
}
