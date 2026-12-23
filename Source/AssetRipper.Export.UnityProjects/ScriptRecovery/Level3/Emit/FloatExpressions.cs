using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// Computes floating-point numbers.
/// </summary>
internal sealed class FloatExpressions
{
	private readonly ExpressionBuilder builder;
	private readonly NumberMethods methods;
	private readonly EmissionRules rules;

	public FloatExpressions(ExpressionBuilder builder, NumberMethods methods, EmissionRules rules)
	{
		this.builder = builder;
		this.methods = methods;
		this.rules = rules;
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
				return BuildSum(term);
			case TermKind.FloatSubtract:
				return BuildOperation(term, CilOpCodes.Sub, false);
			case TermKind.FloatMultiply:
				return BuildOperation(term, CilOpCodes.Mul, true);
			case TermKind.FloatDivide:
				return BuildOperation(term, CilOpCodes.Div, false);
			case TermKind.FloatRemainder:
				return BuildOperation(term, CilOpCodes.Rem, false);
			case TermKind.Xor when term.Arguments.Length == 1 && term.Value == TermFactory.SignBit(term.Width):
				return Build(term.Arguments[0]).Then(CilOpCodes.Neg);
			case TermKind.ZeroExtend when FloatFacts.FindAbsolute(term) is { } number:
				return BuildCall([number], NumberFunction.Absolute);
			case TermKind.FloatSquareRoot:
				return BuildCall(term.Arguments, NumberFunction.SquareRoot);
			case TermKind.FloatRound:
				return BuildCall(term.Arguments, (FloatRounding)(int)term.Value switch
				{
					FloatRounding.Floor => NumberFunction.Floor,
					FloatRounding.Ceiling => NumberFunction.Ceiling,
					FloatRounding.ToEven => NumberFunction.RoundToEven,
					_ => throw ExpressionBuilder.NotExpressible(term),
				});
			case TermKind.FloatFunction:
				return BuildCall(term.Arguments, (NumberFunction)(int)term.Value);
			case TermKind.IfThenElse:
				return builder.BuildChoice(term, Build);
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
			case TermKind.FloatUnordered when term.Arguments[0] == term.Arguments[1]:
				// Only a value that is not a number differs from itself.
				return ConditionExpressions.Negate(BuildOperation(term, CilOpCodes.Ceq, false));
			default:
				throw ExpressionBuilder.NotExpressible(term);
		}
	}

	/// <summary>
	/// Adds two numbers, or subtracts a constant if the second one is negative.
	/// </summary>
	private IlExpression BuildSum(Term term)
	{
		Term? constant = term.Arguments.FirstOrDefault(FloatFacts.IsNumber);
		if (constant is null || constant.Value < TermFactory.SignBit(term.Width))
		{
			return BuildOperation(term, CilOpCodes.Add, true);
		}
		Term other = term.Arguments[0] == constant ? term.Arguments[1] : term.Arguments[0];
		Term opposite = builder.Terms.Constant(constant.Value ^ TermFactory.SignBit(term.Width), term.Width);
		return new IlExpression([Build(other), Build(opposite)], new CilInstruction(CilOpCodes.Sub));
	}

	/// <summary>
	/// Calls the method that stands for a function of the C library.
	/// </summary>
	/// <remarks>
	/// If the machine code initializes the class of one of the possible methods, that is the one that the source calls. The exact functions
	/// give the same result with 64 bits, and older scripts use those of <c>System.Math</c> with conversions.
	/// </remarks>
	private IlExpression BuildCall(ImmutableArray<Term> arguments, NumberFunction function)
	{
		int width = arguments[0].Width;
		List<ManagedMethod> candidates = [.. methods.FindAll(function, width)];
		if (width == 32 && function < NumberFunction.Sine)
		{
			candidates.AddRange(methods.FindAll(function, 64));
		}
		ManagedMethod method = candidates.Find(m => rules.GetInitializedClass(m) is { } type && builder.Timeline.GetInitialization(type) > 0)
			?? candidates.FirstOrDefault()
			?? throw new StubException(StubReason.NotExpressible, $"{function} without a method");
		rules.CheckCall(method, null);
		bool isWidened = method.ReturnType.Width != width;
		ImmutableArray<IlExpression> operands = [.. arguments.Select(a => isWidened ? Build(a).Then(CilOpCodes.Conv_R8) : Build(a))];
		IlExpression call = new(new CilInstruction(CilOpCodes.Call, MemberReferences.GetOperand(method)), operands, null, rules.GetInitializedClass(method), null);
		return isWidened ? call.Then(CilOpCodes.Conv_R4) : call;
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
		if (integer.Kind is TermKind.ZeroExtend && integer.Arguments[0].Width == 32)
		{
			return builder.Integers.Build(integer.Arguments[0], 32, false, true).Then(CilOpCodes.Conv_R_Un).Then(conversion);
		}
		return builder.Integers.Build(integer, integer.Width <= 32 ? 32 : 64, true, true).Then(conversion);
	}
}
