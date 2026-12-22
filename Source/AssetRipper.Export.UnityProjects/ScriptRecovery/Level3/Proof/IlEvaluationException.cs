using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;

/// <summary>
/// Thrown while IL is evaluated, when the IL is not valid or its meaning is not known.
/// </summary>
/// <remarks>
/// It never leaves the proof part: <see cref="BodyChecker"/> turns it into a <see cref="CheckResult"/>. A limit that is exceeded is a
/// <see cref="StubException"/> instead.
/// </remarks>
internal sealed class IlEvaluationException : Exception
{
	/// <summary>
	/// The obligation that the instruction violates.
	/// </summary>
	public ProofObligation Obligation { get; }

	private IlEvaluationException(ProofObligation obligation, string detail)
		: base(detail)
	{
		Obligation = obligation;
	}

	/// <summary>
	/// The IL breaks a rule of the stack or of types.
	/// </summary>
	public static IlEvaluationException Invalid(string detail)
	{
		return new IlEvaluationException(ProofObligation.ValidBody, detail);
	}

	/// <summary>
	/// The IL may be valid, but the evaluator has no exact meaning for it.
	/// </summary>
	public static IlEvaluationException Unknown(string detail)
	{
		return new IlEvaluationException(ProofObligation.KnownInstructions, detail);
	}

	/// <summary>
	/// The IL computes with something that is not a number.
	/// </summary>
	public static IlEvaluationException Undefined(string detail)
	{
		return new IlEvaluationException(ProofObligation.DefinedValues, detail);
	}
}
