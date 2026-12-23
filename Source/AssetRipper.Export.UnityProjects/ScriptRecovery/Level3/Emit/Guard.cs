using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// An exception that an instruction throws by itself.
/// </summary>
/// <param name="Condition">The condition under which it does, or under which an object has the right type.</param>
/// <param name="Exception">The exception.</param>
/// <param name="Reference">
/// The object whose type is checked, or null if the check is not about a type. An object that is null passes such a check.
/// </param>
internal readonly record struct Guard(Term Condition, RuntimeException Exception, Term? Reference = null)
{
	/// <summary>
	/// The check whether an index is in an array.
	/// </summary>
	public static Guard ForIndex(TermFactory terms, Term array, Term index)
	{
		return new Guard(terms.IsOutOfRange(array, index), RuntimeException.IndexOutOfRange);
	}

	/// <summary>
	/// The check of <c>castclass</c>.
	/// </summary>
	public static Guard ForCast(TermFactory terms, Term reference, ManagedType type)
	{
		return new Guard(terms.IsInstance(reference, type), RuntimeException.InvalidCast, reference);
	}

	/// <summary>
	/// The check whether an object can be stored in an array.
	/// </summary>
	public static Guard ForElement(TermFactory terms, Term array, Term reference)
	{
		return new Guard(terms.FitsArray(reference, array), RuntimeException.ArrayTypeMismatch, reference);
	}

	/// <summary>
	/// The check whether an object can be unboxed.
	/// </summary>
	public static Guard ForUnboxing(TermFactory terms, Term reference, ManagedType type)
	{
		return new Guard(terms.Not(terms.IsBoxed(reference, type)), RuntimeException.InvalidCast);
	}

	/// <summary>
	/// The condition under which the exception is thrown.
	/// </summary>
	/// <param name="terms">The factory of the method.</param>
	/// <param name="timeline">What is known in the block.</param>
	/// <param name="position">The position at which the instruction runs.</param>
	public Term GetFailure(TermFactory terms, BlockTimeline timeline, int position)
	{
		return Reference is null ? Condition : ConditionFacts.GetMismatch(terms, Reference, Condition, timeline.IsNonNull(Reference, position));
	}
}
