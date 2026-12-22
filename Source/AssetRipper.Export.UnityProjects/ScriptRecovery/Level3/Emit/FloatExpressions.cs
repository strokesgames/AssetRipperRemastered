using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// Computes floating-point numbers.
/// </summary>
internal sealed class FloatExpressions
{
	private readonly ExpressionBuilder builder;

	public FloatExpressions(ExpressionBuilder builder)
	{
		this.builder = builder;
	}

	/// <summary>
	/// Computes a number of 32 or 64 bits.
	/// </summary>
	public IlExpression Build(Term term)
	{
		if (term.IsConstant)
		{
			CilInstruction? constant = term.Width == 32
				? NumberConstants.FindSingle((uint)term.Value) is { } single ? new CilInstruction(CilOpCodes.Ldc_R4, single) : null
				: NumberConstants.FindDouble((ulong)term.Value) is { } number ? new CilInstruction(CilOpCodes.Ldc_R8, number) : null;
			return constant is null
				? throw new StubException(StubReason.NotExpressible, "NaN with other bits than the constant of C#")
				: new IlExpression([], constant);
		}
		if (builder.TryBuildLeaf(term, out IlExpression? leaf, out ManagedType? type))
		{
			return type.Kind is ManagedTypeKind.Float ? leaf : throw new StubException(StubReason.NotExpressible, $"{type} as a floating-point number");
		}
		switch (term.Kind)
		{
			case TermKind.FloatAdd:
				return BuildOperation(term, CilOpCodes.Add, true);
			case TermKind.FloatSubtract:
				return BuildOperation(term, CilOpCodes.Sub, false);
			case TermKind.FloatMultiply:
				return BuildOperation(term, CilOpCodes.Mul, true);
			case TermKind.FloatDivide:
				return BuildOperation(term, CilOpCodes.Div, false);
			case TermKind.FloatRemainder:
				return BuildOperation(term, CilOpCodes.Rem, false);
			case TermKind.Xor when term.Arguments.Length == 1 && term.Value == TermFactory.SignBit(term.Width):
				// The decompiler prints "neg" as "0f - x", which gives 0 instead of -0 for x = 0.
				throw new StubException(StubReason.NotExpressible, "negated floating-point number");
			case TermKind.ConvertFloat:
				return Build(term.Arguments[0]).Then(term.Width == 32 ? CilOpCodes.Conv_R4 : CilOpCodes.Conv_R8);
			case TermKind.ConvertSignedToFloat:
				return BuildConversion(term);
			default:
				throw ExpressionBuilder.NotExpressible(term);
		}
	}

	/// <summary>
	/// Compares two numbers.
	/// </summary>
	public IlExpression BuildComparison(Term term)
	{
		switch (term.Kind)
		{
			case TermKind.FloatEqual:
				return BuildOperation(term, CilOpCodes.Ceq, true);
			case TermKind.FloatGreater:
				return BuildOperation(term, CilOpCodes.Cgt, false);
			case TermKind.FloatGreaterOrEqual:
				return ConditionExpressions.Negate(BuildOperation(term, CilOpCodes.Clt_Un, false));
			default:
				throw ExpressionBuilder.NotExpressible(term);
		}
	}

	private IlExpression BuildOperation(Term term, CilOpCode opCode, bool isCommutative)
	{
		Term a = term.Arguments[0];
		Term b = term.Arguments[1];
		if (isCommutative && (builder.Timeline.GetDeadline(b) < builder.Timeline.GetDeadline(a) || (a.IsConstant && !b.IsConstant)))
		{
			(a, b) = (b, a);
		}
		return new IlExpression([Build(a), Build(b)], new CilInstruction(opCode));
	}

	/// <summary>
	/// Converts an integer. One of 65 bits is an unsigned number of 64, which IL only converts to 64 bits in one step.
	/// </summary>
	private IlExpression BuildConversion(Term term)
	{
		Term integer = term.Arguments[0];
		CilOpCode conversion = term.Width == 32 ? CilOpCodes.Conv_R4 : CilOpCodes.Conv_R8;
		if (term.Width == 64 && integer.Width == 65 && integer.Kind is TermKind.ZeroExtend)
		{
			return builder.Integers.Build(integer.Arguments[0], 64, false, true).Then(CilOpCodes.Conv_R_Un).Then(conversion);
		}
		return builder.Integers.Build(integer, integer.Width <= 32 ? 32 : 64, true, true).Then(conversion);
	}
}
