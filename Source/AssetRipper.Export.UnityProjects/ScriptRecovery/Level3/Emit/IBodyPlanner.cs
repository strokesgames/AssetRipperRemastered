using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// Decides how a lifted method is written.
/// </summary>
/// <remarks>
/// Produced and consumed by the emission part. The planner is the one who says why a method has no counterpart in C#: a member that
/// cannot be accessed, a null check or class initialization that no instruction repeats, or a constructor that does not call exactly
/// one other constructor before any branch. The checker finds the same problems, but only as a failed proof.
/// </remarks>
internal interface IBodyPlanner
{
	/// <summary>
	/// Plans the body of a method.
	/// </summary>
	/// <param name="method">The method.</param>
	/// <param name="isPlain">Whether loops stay as they are in the machine code, which is easier to prove.</param>
	/// <exception cref="StubException">The method has no counterpart in C#. The reason names what is missing.</exception>
	BodyPlan Plan(LiftedMethod method, bool isPlain = false);

	/// <summary>
	/// Puts the call of <c>Dispose</c> back into the handler around an iterator, if the native compiler has used the code there.
	/// </summary>
	/// <returns>The method itself if there is nothing to change.</returns>
	LiftedMethod RestoreDispose(LiftedMethod method);
}
