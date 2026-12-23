using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;

/// <summary>
/// Knows which variables of the caller have the place of the frame variables of a method whose code is done again.
/// </summary>
internal interface ICalleeFrames
{
	/// <summary>
	/// The variables for the next method whose code begins.
	/// </summary>
	/// <param name="callee">The machine code of the method, which has frame variables.</param>
	/// <returns>The number of a variable of the caller for each one of the method, or null if there are none.</returns>
	ImmutableArray<int>? Enter(LiftedMethod callee);
}
