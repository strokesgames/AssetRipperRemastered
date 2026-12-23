using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

/// <summary>
/// Draws conclusions from the conditions that certainly do not hold.
/// </summary>
/// <remarks>
/// The length of an array never changes. Once an index is known to be in range, every smaller constant index is too, and compilers
/// leave out the check for it. The class of an object never changes either. Machine code and IL both ask here, so one of them can
/// have a check that the other one does not need.
/// </remarks>
internal static class ConditionFacts
{
	/// <summary>
	/// Whether a condition certainly does not hold.
	/// </summary>
	/// <param name="refuted">The conditions that do not hold.</param>
	/// <param name="isNonNull">Whether a reference is certainly not null.</param>
	/// <param name="condition">The condition.</param>
	public static bool IsRefuted(IEnumerable<Term> refuted, Predicate<Term> isNonNull, Term condition)
	{
		if (condition.IsZero || IsMismatchOfTested(condition))
		{
			return true;
		}
		bool isAboutLength = TryGetMissingLength(condition, out Term? array, out UInt128 length);
		bool isAboutType = condition.Kind is TermKind.And || condition is { Kind: TermKind.Not, Arguments: [{ Kind: TermKind.IsInstance or TermKind.IsBoxed or TermKind.FitsArray }] };
		foreach (Term known in refuted)
		{
			if (known == condition)
			{
				return true;
			}
			if (!isAboutLength && !isAboutType)
			{
				continue;
			}
			if (IsMismatchOf(condition, known) || IsWrongBox(condition, known) || (IsMismatchOf(known, condition) && isNonNull(condition.Arguments[0].Arguments[0])) || (isAboutLength && TryGetMissingLength(known, out Term? other, out UInt128 otherLength) && other == array && otherLength >= length))
			{
				return true;
			}
		}
		return false;
	}

	/// <summary>
	/// The condition under which an object has the wrong type.
	/// </summary>
	/// <param name="terms">The factory of the method.</param>
	/// <param name="reference">The object.</param>
	/// <param name="isRight">Whether it is not null and has the right type.</param>
	/// <param name="isNonNull">Whether it is certainly not null. If it can be null, null is not wrong.</param>
	public static Term GetMismatch(TermFactory terms, Term reference, Term isRight, bool isNonNull)
	{
		Term isWrong = terms.Not(isRight);
		return isNonNull ? isWrong : terms.And(terms.Not(terms.IsZero(reference)), isWrong);
	}

	/// <summary>
	/// The type that an object has, or that it has unless it is null, because a condition does not hold. Null if the condition says
	/// something else.
	/// </summary>
	public static ManagedType? FindCast(Term refuted, Term reference)
	{
		if (refuted.Kind is TermKind.And)
		{
			foreach (Term part in refuted.Arguments)
			{
				if (IsMismatchOf(refuted, part))
				{
					refuted = part;
					break;
				}
			}
		}
		return refuted is { Kind: TermKind.Not, Arguments: [{ Kind: TermKind.IsInstance, Tag: ManagedType type } isInstance] } && isInstance.Arguments[0] == reference ? type : null;
	}

	/// <summary>
	/// The object that a refuted condition gives a type, or null if the condition says something else.
	/// </summary>
	public static Term? FindCastReference(Term refuted)
	{
		if (refuted.Kind is TermKind.And)
		{
			return refuted.Arguments.Where(a => IsMismatchOf(refuted, a)).Select(FindCastReference).FirstOrDefault();
		}
		return refuted is { Kind: TermKind.Not, Arguments: [{ Kind: TermKind.IsInstance } isInstance] } ? isInstance.Arguments[0] : null;
	}

	/// <summary>
	/// The object whose type a condition is about, or null if it is about something else.
	/// </summary>
	public static Term? FindSubject(Term refuted)
	{
		if (refuted.Kind is TermKind.And)
		{
			return refuted.Arguments.Where(a => IsMismatchOf(refuted, a)).Select(FindSubject).FirstOrDefault();
		}
		return refuted is { Kind: TermKind.Not, Arguments: [{ Kind: TermKind.IsInstance or TermKind.IsBoxed } test] } ? test.Arguments[0] : null;
	}

	/// <summary>
	/// The type to which an object can be unboxed because a condition does not hold, or null if the condition says something else.
	/// </summary>
	public static ManagedType? FindUnboxing(Term refuted, Term reference)
	{
		return refuted is { Kind: TermKind.Not, Arguments: [{ Kind: TermKind.IsBoxed or TermKind.IsInstance, Tag: ManagedType { IsValueType: true, IsNullable: false } type } isRight] }
			&& isRight.Arguments[0] == reference ? type : null;
	}

	/// <summary>
	/// The object that a value is unless it has the wrong type, in which case the value is null, as <c>isinst</c> gives it. Null if the
	/// value is something else.
	/// </summary>
	public static Term? FindTested(Term value)
	{
		return value is { Kind: TermKind.IfThenElse, Arguments: [{ Kind: TermKind.IsInstance } isInstance, Term reference, { IsZero: true }] } && isInstance.Arguments[0] == reference
			? reference
			: null;
	}

	/// <summary>
	/// The variable that has the length of an array, and the length, if that is what a condition says. Machine code reads the length once
	/// before a loop and keeps it.
	/// </summary>
	public static (Term Number, Term Length)? FindKnownLength(Term condition)
	{
		if (condition is not { Kind: TermKind.Equal, Arguments: [Term a, Term b] })
		{
			return null;
		}
		return IsLength(b) && a.Kind is TermKind.Symbol ? (a, b) : IsLength(a) && b.Kind is TermKind.Symbol ? (b, a) : null;

		static bool IsLength(Term term)
		{
			return term is { Kind: TermKind.ZeroExtend, Arguments: [{ Kind: TermKind.ArrayLength }] };
		}
	}

	/// <summary>
	/// The variable that has the same object as a field of an argument, and the load of the field, if that is what a condition says. Machine
	/// code reads the field once and keeps the object in a register.
	/// </summary>
	public static (Term Variable, Term Load)? FindKnownObject(Term condition)
	{
		if (condition is not { Kind: TermKind.Equal, Arguments: [{ IsReference: true } a, { IsReference: true } b] })
		{
			return null;
		}
		return IsField(b) && a.Kind is TermKind.Symbol ? (a, b) : IsField(a) && b.Kind is TermKind.Symbol ? (b, a) : null;

		static bool IsField(Term term)
		{
			return term is { Kind: TermKind.Load, Arguments: [{ Kind: TermKind.Memory }, { Kind: TermKind.FieldAddress, Arguments: [{ Kind: TermKind.Argument }] }] };
		}
	}

	/// <summary>
	/// Whether one condition is that an object is neither null nor of the right type, and another one that it is not of the right type.
	/// If the second one does not hold, neither does the first. It is the other way round only for an object that is not null.
	/// </summary>
	private static bool IsMismatchOf(Term known, Term condition)
	{
		return condition is { Kind: TermKind.Not, Arguments: [{ Kind: TermKind.IsInstance or TermKind.FitsArray } isRight] }
			&& known is { Kind: TermKind.And, Arguments: [Term a, Term b] }
			&& (a == condition || b == condition)
			&& (a == condition ? b : a) is { Kind: TermKind.Not, Arguments: [{ Kind: TermKind.Equal, Arguments: [Term reference, { IsZero: true }] }] }
			&& reference == isRight.Arguments[0];
	}

	/// <summary>
	/// Whether a condition is that an object is neither null nor of the type for which it was just tested. The test has left null in
	/// place of an object of another type, so that never holds.
	/// </summary>
	private static bool IsMismatchOfTested(Term condition)
	{
		return condition is { Kind: TermKind.And, Arguments: [Term first, Term second] }
			&& (first is { Kind: TermKind.Not, Arguments: [{ Kind: TermKind.IsInstance }] } ? first : second) is { Kind: TermKind.Not, Arguments: [{ Kind: TermKind.IsInstance } isInstance] } mismatch
			&& IsMismatchOf(condition, mismatch)
			&& FindTested(isInstance.Arguments[0]) is not null
			&& isInstance.Arguments[0].Arguments[0].Tag == isInstance.Tag;
	}

	/// <summary>
	/// Whether one condition is that an object cannot be unboxed to a type, and another one that it is no instance of it. An object
	/// that is one can be unboxed. It is not the other way round, because an enum can be unboxed to its underlying type.
	/// </summary>
	private static bool IsWrongBox(Term condition, Term known)
	{
		return condition is { Kind: TermKind.Not, Arguments: [{ Kind: TermKind.IsBoxed } isBoxed] }
			&& known is { Kind: TermKind.Not, Arguments: [{ Kind: TermKind.IsInstance } isInstance] }
			&& isBoxed.Tag == isInstance.Tag && isBoxed.Arguments[0] == isInstance.Arguments[0];
	}

	/// <summary>
	/// Recognizes the condition that an array is shorter than a constant.
	/// </summary>
	private static bool TryGetMissingLength(Term condition, [NotNullWhen(true)] out Term? array, out UInt128 length)
	{
		array = null;
		length = UInt128.Zero;
		if (condition.Kind is not (TermKind.Equal or TermKind.LessUnsigned)
			|| condition.Arguments is not [{ Kind: TermKind.ArrayLength } arrayLength, { IsConstant: true } constant])
		{
			return false;
		}
		if (condition.Kind is TermKind.Equal)
		{
			// Being shorter than 1 is written as being 0.
			if (!constant.IsZero)
			{
				return false;
			}
			length = UInt128.One;
		}
		else
		{
			length = constant.Value;
		}
		array = arrayLength.Arguments[0];
		return true;
	}
}
