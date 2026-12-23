using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;

/// <summary>
/// Proves that generated IL does the same as the machine code it was generated from.
/// </summary>
/// <remarks>
/// <para>
/// Produced by the proof part. Consumed by <see cref="NativeBodyEngine"/>, which only accepts what the checker accepts.
/// </para>
/// <para>
/// The checker reads the IL itself, with an evaluator that knows nothing about the planner. It compares terms by reference in the
/// factory of the lifted method; it never tries to repair a difference. It may trust <see cref="LiftedMethod"/>, except for the facts
/// on entry to a block, and nothing else.
/// </para>
/// </remarks>
internal interface IBodyChecker
{
	/// <summary>
	/// Checks a body.
	/// </summary>
	/// <param name="method">The meaning of the machine code. The checker adds terms to its <see cref="TermFactory"/>.</param>
	/// <param name="body">The generated body.</param>
	/// <exception cref="StubException">The proof exceeds a limit.</exception>
	CheckResult Check(LiftedMethod method, GeneratedBody body);

	/// <summary>
	/// Checks the body of a generic method with the machine code of another instance than the one that it was generated from.
	/// </summary>
	/// <remarks>
	/// The body must have passed <see cref="Check"/> before, because this does not ask again whether C# can name its members. The source
	/// names them with the parameters of the method. That an instance has a private type in their place says nothing about the source.
	/// </remarks>
	/// <param name="instance">The meaning of the machine code of the other instance.</param>
	/// <param name="original">That of the instance that the witness is about.</param>
	/// <param name="body">The generated body.</param>
	/// <exception cref="StubException">The proof exceeds a limit.</exception>
	CheckResult CheckInstance(LiftedMethod instance, LiftedMethod original, GeneratedBody body);
}
