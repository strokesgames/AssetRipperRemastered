using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Handlers;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// A <c>try</c> block of a generated body.
/// </summary>
/// <param name="Handler">
/// The number of the block where the machine code handles the exceptions. It is not written. In the plan it only leads to the handlers.
/// </param>
/// <param name="Clauses">The handlers in their order.</param>
internal sealed record PlannedRegion(int Handler, ImmutableArray<PlannedClause> Clauses)
{
	/// <summary>
	/// Other handlers of the machine code that do the same.
	/// </summary>
	public ImmutableArray<EqualHandler> Others { get; init; } = [];
}
