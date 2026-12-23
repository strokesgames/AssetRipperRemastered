using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;

/// <summary>
/// What the evaluator notes about a path besides its effects, for the rules that are not about values.
/// </summary>
internal sealed class IlTrace
{
	/// <summary>
	/// The members that the instructions on the path name, in order.
	/// </summary>
	public List<IlMemberUse> Members { get; } = [];

	/// <summary>
	/// The calls of constructors on existing objects, in order.
	/// </summary>
	public List<IlConstructorCall> ConstructorCalls { get; } = [];

	/// <summary>
	/// The methods whose calls were skipped because the witness says that they do nothing.
	/// </summary>
	public List<ManagedMethod> SkippedCalls { get; } = [];

	/// <summary>
	/// The variables of the frame that a constructor fills in a <c>try</c> block, and where its exception would go.
	/// </summary>
	public List<(int Variable, ExceptionWay Way)> FilledVariables { get; } = [];
}
