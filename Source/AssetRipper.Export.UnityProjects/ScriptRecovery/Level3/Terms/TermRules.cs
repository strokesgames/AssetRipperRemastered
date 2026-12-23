using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using System.Collections.Immutable;
using System.Runtime.InteropServices;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

/// <summary>
/// Applies the rules to terms that already exist.
/// </summary>
/// <remarks>
/// <para>
/// The rules themselves are in <see cref="LinearSum"/>, <see cref="ArithmeticRules"/>, <see cref="BitwiseRules"/>,
/// <see cref="ShiftRules"/>, <see cref="SliceRules"/>, <see cref="ConditionRules"/>, <see cref="ComparisonRules"/>,
/// <see cref="FloatRules"/>, <see cref="MemoryRules"/> and <see cref="StructureRules"/>.
/// </para>
/// <para>
/// A rule must keep the meaning in <see cref="TermKind"/> for all inputs, must make terms smaller or move them towards a normal form,
/// so that applying rules ends, and must give the same term again when it is applied to its own result. A new rule comes with a
/// test of its own, and the operation it applies to must be covered by the random test.
/// </para>
/// </remarks>
internal static class TermRules
{
	/// <summary>
	/// Replaces parts of a term and brings everything above them into normal form again.
	/// </summary>
	public static Term Substitute(TermFactory factory, Term term, IReadOnlyDictionary<Term, Term> replacements)
	{
		// A term is created after its parts, so one that is older than everything that is replaced stays as it is.
		int oldest = int.MaxValue;
		foreach (Term original in replacements.Keys)
		{
			oldest = int.Min(oldest, original.Id);
		}
		Dictionary<Term, Term>? results = null;
		return Substitute(factory, term, replacements, oldest, ref results);
	}

	/// <summary>
	/// Applies the operation of a term to other operands.
	/// </summary>
	/// <param name="factory">The factory of all these terms.</param>
	/// <param name="term">The term whose kind, value, tag and factors are used.</param>
	/// <param name="arguments">The operands, each with the width of the one it replaces.</param>
	/// <returns>The term itself if the operands are its own.</returns>
	public static Term Rebuild(TermFactory factory, Term term, ImmutableArray<Term> arguments)
	{
		int width = term.Width;
		switch (term.Kind)
		{
			case TermKind.MemoryUpdate:
				return factory.MemoryUpdate(arguments[0], arguments[1], (ManagedType)term.Tag!, arguments[2]);
			case TermKind.Load:
				return Narrow(factory, factory.Load(arguments[0], arguments[1], (ManagedType)term.Tag!), width);
			case TermKind.FieldAddress:
				return factory.FieldAddress(arguments.IsEmpty ? null : arguments[0], (ManagedField)term.Tag!);
			case TermKind.ElementAddress:
				return factory.ElementAddress(arguments[0], arguments[1], (ManagedType)term.Tag!);
			case TermKind.ArrayLength:
				return Narrow(factory, factory.ArrayLength(arguments[0]), width);
			case TermKind.Aggregate:
				return factory.Aggregate((ManagedType)term.Tag!, arguments);
			case TermKind.Member:
				return Narrow(factory, factory.Member(arguments[0], (int)term.Value, (ManagedType)term.Tag!), width);
			case TermKind.Linear:
				LinearSum sum = new(factory, width);
				sum.Add(factory.Constant(term.Value, width), UInt128.One);
				for (int i = 0; i < arguments.Length; i++)
				{
					sum.Add(arguments[i], term.Factors[i]);
				}
				return sum.ToTerm();
			case TermKind.Multiply:
				return ArithmeticRules.Multiply(factory, width, arguments);
			case TermKind.DivideUnsigned or TermKind.DivideSigned:
				return factory.Divide(term.Kind is TermKind.DivideSigned, arguments[0], arguments[1]);
			case TermKind.RemainderUnsigned or TermKind.RemainderSigned:
				return factory.Remainder(term.Kind is TermKind.RemainderSigned, arguments[0], arguments[1]);
			case TermKind.And:
				return BitwiseRules.And(factory, width, arguments.AsSpan(), term.Value);
			case TermKind.Or:
				return BitwiseRules.Or(factory, width, arguments.AsSpan(), term.Value);
			case TermKind.Xor:
				return BitwiseRules.Xor(factory, width, arguments.AsSpan(), term.Value);
			case TermKind.ShiftLeft:
				return factory.ShiftLeft(arguments[0], arguments[1]);
			case TermKind.ShiftRight:
				return factory.ShiftRight(arguments[0], arguments[1]);
			case TermKind.ShiftRightSigned:
				return factory.ShiftRightSigned(arguments[0], arguments[1]);
			case TermKind.ZeroExtend:
				return factory.ZeroExtend(arguments[0], width);
			case TermKind.SignExtend:
				return factory.SignExtend(arguments[0], width);
			case TermKind.Extract:
				return factory.Extract(arguments[0], (int)term.Value, width);
			case TermKind.Concat:
				return factory.Concat(arguments);
			case TermKind.Not:
				return factory.Not(arguments[0]);
			case TermKind.Equal:
				return factory.Equal(arguments[0], arguments[1]);
			case TermKind.LessUnsigned or TermKind.LessSigned:
				return factory.Less(term.Kind is TermKind.LessSigned, arguments[0], arguments[1]);
			case TermKind.IfThenElse:
				return factory.IfThenElse(arguments[0], arguments[1], arguments[2]);
			case >= TermKind.FloatAdd and <= TermKind.FloatSquareRoot:
				return factory.FloatOperation(term.Kind, arguments);
			case TermKind.FloatRound:
				return factory.FloatRound((FloatRounding)(int)term.Value, arguments[0]);
			case TermKind.FloatFunction:
				return factory.FloatFunction((NumberFunction)(int)term.Value, arguments);
			case >= TermKind.FloatEqual and <= TermKind.FloatUnordered:
				return factory.FloatCompare(term.Kind, arguments[0], arguments[1]);
			case TermKind.ConvertSignedToFloat:
				return factory.ConvertIntegerToFloat(true, arguments[0], width);
			case TermKind.ConvertFloatToSigned:
				return factory.ConvertFloatToSigned(arguments[0], width);
			case TermKind.ConvertFloat:
				return factory.ConvertFloat(arguments[0], width);
			case TermKind.IsInstance:
				return factory.IsInstance(arguments[0], (ManagedType)term.Tag!);
			case TermKind.FitsArray:
				return factory.FitsArray(arguments[0], arguments[1]);
			case TermKind.IsBoxed:
				return factory.IsBoxed(arguments[0], (ManagedType)term.Tag!);
			case TermKind.BoxedValueAddress:
				return factory.BoxedValueAddress(arguments[0], (ManagedType)term.Tag!);
			default:
				return term;
		}
	}

	private static Term Substitute(TermFactory factory, Term term, IReadOnlyDictionary<Term, Term> replacements, int oldest, ref Dictionary<Term, Term>? results)
	{
		if (term.Id < oldest)
		{
			return term;
		}
		if (replacements.TryGetValue(term, out Term? replacement))
		{
			return replacement.Width == term.Width
				? replacement
				: throw new ArgumentException($"{replacement} does not have the width of {term}.", nameof(replacements));
		}
		if (term.Arguments.IsEmpty)
		{
			return term;
		}
		results ??= [];
		if (!results.TryGetValue(term, out Term? result))
		{
			// Most terms stay as they are, and then nothing is allocated.
			ImmutableArray<Term> arguments = term.Arguments;
			Term[]? changed = null;
			for (int i = 0; i < arguments.Length; i++)
			{
				Term argument = Substitute(factory, arguments[i], replacements, oldest, ref results);
				if (changed is null && argument != arguments[i])
				{
					changed = [.. arguments];
				}
				if (changed is not null)
				{
					changed[i] = argument;
				}
			}
			result = changed is null ? term : Rebuild(factory, term, ImmutableCollectionsMarshal.AsImmutableArray(changed));
			results.Add(term, result);
		}
		return result;
	}

	/// <summary>
	/// A few leaves are created together with an extension, of which only the inside is wanted here.
	/// </summary>
	private static Term Narrow(TermFactory factory, Term term, int width)
	{
		return width == 0 ? term : factory.Truncate(term, width);
	}
}
