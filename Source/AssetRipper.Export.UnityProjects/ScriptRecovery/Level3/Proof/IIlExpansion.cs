using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;

/// <summary>
/// Lets the evaluator look into called methods.
/// </summary>
/// <remarks>
/// Only the comparison with original IL needs this, because a native compiler can put the code of a small method into its callers.
/// The checker works without it: there, a call is always a call.
/// </remarks>
internal interface IIlExpansion
{
	/// <summary>
	/// Starts to evaluate a method in place of its call.
	/// </summary>
	/// <param name="method">The method that is called directly.</param>
	/// <param name="arguments">The IL arguments.</param>
	/// <returns>The state at the start of the method, or null if the call stays a call.</returns>
	IlState? Enter(ManagedMethod method, ImmutableArray<Term> arguments);

	/// <summary>
	/// Creates a variable for the structure that a constructor fills.
	/// </summary>
	/// <returns>The address of the variable.</returns>
	Term CreateVariable(ManagedType type);
}
