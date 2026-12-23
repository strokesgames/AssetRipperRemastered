using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// Computes conditions as 0 or 1, which is what a <see cref="bool"/> is on the stack.
/// </summary>
internal sealed class ConditionExpressions
{
	private readonly ExpressionBuilder builder;

	public ConditionExpressions(ExpressionBuilder builder)
	{
		this.builder = builder;
	}

	/// <summary>
	/// Computes a value of type <see cref="bool"/>.
	/// </summary>
	/// <param name="value">The value, which has 8 bits. C# only makes the values 0 and 1.</param>
	public IlExpression BuildBoolean(Term value)
	{
		if (value.IsConstant && value.Value <= UInt128.One)
		{
			return new IlExpression([], CilInstruction.CreateLdcI4((int)value.Value));
		}
		if (value.Kind is TermKind.ZeroExtend && value.Arguments[0].Width == 1)
		{
			return Build(value.Arguments[0]);
		}
		// A parameter of a block keeps all its bits.
		return builder.TryBuildLeaf(value, out IlExpression? leaf, out ManagedType? type) && type.IsBoolean
			? leaf
			: throw new StubException(StubReason.NotExpressible, $"{value.Kind} as a Boolean");
	}

	/// <summary>
	/// Computes a condition.
	/// </summary>
	/// <param name="term">A term of width 1.</param>
	public IlExpression Build(Term term)
	{
		if (term.IsConstant)
		{
			return new IlExpression([], CilInstruction.CreateLdcI4((int)term.Value));
		}
		if (builder.TryBuildLeaf(term, out IlExpression? leaf, out _))
		{
			return leaf;
		}
		switch (term.Kind)
		{
			case TermKind.Not:
				return BuildNot(term.Arguments[0]);
			case TermKind.Equal:
				return BuildEqual(term.Arguments[0], term.Arguments[1]);
			case TermKind.LessSigned:
				return BuildLess(term.Arguments[0], term.Arguments[1], true);
			case TermKind.LessUnsigned:
				return BuildLess(term.Arguments[0], term.Arguments[1], false);
			case TermKind.And:
				return BuildChain(term.Arguments, CilOpCodes.And);
			case TermKind.Xor:
				return BuildChain(term.Arguments, CilOpCodes.Xor);
			case TermKind.Extract:
				return BuildBitTest(term.Arguments[0], (int)term.Value);
			case TermKind.IsInstance:
				return builder.Objects.BuildTypeTest(term.Arguments[0], (ManagedType)term.Tag!).Then(new CilInstruction(CilOpCodes.Ldnull), new CilInstruction(CilOpCodes.Cgt_Un));
			case TermKind.IfThenElse:
				return builder.BuildChoice(term, Build);
			case >= TermKind.FloatEqual and <= TermKind.FloatUnordered:
				return builder.Floats.BuildComparison(term);
			default:
				return builder.Integers.BuildOperation(term, 32, false, true);
		}
	}

	private IlExpression BuildNot(Term condition)
	{
		if (condition.Kind is TermKind.LessSigned && condition.Arguments[1] is { IsConstant: true } limit && limit.Value == UInt128.One)
		{
			// Not less than 1 is greater than 0, which is what people write.
			return Compare(condition.Arguments[0], builder.Terms.Constant(UInt128.Zero, limit.Width), true, CilOpCodes.Cgt);
		}
		if (condition.Kind is TermKind.And && condition.Arguments.All(a => a.Kind is TermKind.Not))
		{
			return BuildChain(condition.Arguments.Select(a => a.Arguments[0]), CilOpCodes.Or);
		}
		return Negate(Build(condition));
	}

	/// <summary>
	/// Compares two integers of any width or two references.
	/// </summary>
	private IlExpression BuildEqual(Term a, Term b)
	{
		if (a.IsReference || b.IsReference)
		{
			(a, b) = Sort(a, b);
			return new IlExpression([builder.BuildReference(a, null), builder.BuildReference(b, null)], new CilInstruction(CilOpCodes.Ceq));
		}
		(a, b) = Sort(a, b);
		if (b.IsZero && a.Width == 8 && builder.GetStaticType(a) is { IsBoolean: true })
		{
			return Negate(BuildBoolean(a));
		}
		return Compare(a, b, IsSigned(a) ?? IsSigned(b) ?? true, CilOpCodes.Ceq);
	}

	private IlExpression BuildLess(Term a, Term b, bool isSigned)
	{
		// Values narrower than the slot are never negative in it if they are widened with zeros.
		bool isPlain = isSigned || a.Width < 32;
		return Sort(a, b).Item1 == a
			? Compare(a, b, isSigned, isPlain ? CilOpCodes.Clt : CilOpCodes.Clt_Un)
			: Compare(b, a, isSigned, isPlain ? CilOpCodes.Cgt : CilOpCodes.Cgt_Un);
	}

	private IlExpression Compare(Term a, Term b, bool isSigned, CilOpCode opCode)
	{
		int slot = a.Width <= 32 ? 32 : 64;
		return new IlExpression([builder.Integers.Build(a, slot, isSigned, true), builder.Integers.Build(b, slot, isSigned, true)], new CilInstruction(opCode));
	}

	/// <summary>
	/// Tests a single bit. For the highest one, that is whether the number is negative.
	/// </summary>
	private IlExpression BuildBitTest(Term value, int bit)
	{
		if (bit == value.Width - 1)
		{
			return Compare(value, builder.Terms.Constant(UInt128.Zero, value.Width), true, CilOpCodes.Clt);
		}
		int slot = value.Width <= 32 ? 32 : 64;
		IlExpression mask = builder.Integers.Build(builder.Terms.Constant(UInt128.One << bit, slot), slot, true, true);
		IlExpression zero = builder.Integers.Build(builder.Terms.Constant(UInt128.Zero, slot), slot, true, true);
		IlExpression masked = new([builder.Integers.Build(value, slot, false, false), mask], new CilInstruction(CilOpCodes.And));
		return new IlExpression([masked, zero], new CilInstruction(CilOpCodes.Cgt_Un));
	}

	private IlExpression BuildChain(IEnumerable<Term> conditions, CilOpCode opCode)
	{
		IlExpression? result = null;
		foreach (Term condition in conditions.OrderBy(builder.Timeline.GetDeadline))
		{
			IlExpression operand = Build(condition);
			result = result is null ? operand : new IlExpression([result, operand], new CilInstruction(opCode));
		}
		return result!;
	}

	/// <summary>
	/// The opposite of a condition.
	/// </summary>
	internal static IlExpression Negate(IlExpression condition)
	{
		return condition.Then(new CilInstruction(CilOpCodes.Ldc_I4_0), new CilInstruction(CilOpCodes.Ceq));
	}

	/// <summary>
	/// Two operands in the order in which they are computed: as the effects need it, and constants last. Two arguments keep the order
	/// of the parameters.
	/// </summary>
	private (Term, Term) Sort(Term a, Term b)
	{
		bool isSwapped = builder.Timeline.GetDeadline(b) < builder.Timeline.GetDeadline(a)
			|| (a.IsConstant && !b.IsConstant)
			|| (a.Kind is TermKind.Argument && b.Kind is TermKind.Argument && a.Value > b.Value);
		return isSwapped ? (b, a) : (a, b);
	}

	/// <summary>
	/// Whether a value has a signed type, or null if its form does not tell.
	/// </summary>
	private static bool? IsSigned(Term term)
	{
		return term.Kind switch
		{
			TermKind.ZeroExtend => false,
			TermKind.SignExtend => true,
			_ => term.Type?.IsSigned,
		};
	}
}
