namespace AssetRipper.ShaderDecompiler.Usil.Readability;

/// <summary>
/// Which instructions the HLSL writer can write as an expression, and which operands it reads exactly once in a single
/// expression, so that an expression can take the place of the operand.
/// </summary>
/// <remarks>
/// <see cref="UsilExpressionFolder"/> decides what to inline from these rules, and the writer checks them again before it
/// inlines anything.
/// </remarks>
internal static class UsilInlining
{
	/// <summary>
	/// Whether <paramref name="instruction"/> computes a value without side effects that its writer writes as one
	/// assignment, so the value can be written as an expression.
	/// </summary>
	public static bool CanInlineDefinition(UsilInstruction instruction)
	{
		if (instruction.Commented || instruction.ElementLocal is not null
			|| instruction.DestOperand is not { OperandType: UsilOperandType.TempRegister, ArrayRelative: null, LaneStorage: null } dest
			|| dest.Mask.Length == 0 || dest.Negative || dest.AbsoluteValue || dest.Children.Length > 0)
		{
			return false;
		}
		switch (instruction.InstructionType)
		{
			case UsilInstructionType.Move:
			case UsilInstructionType.MoveConditional:
			case UsilInstructionType.Add:
			case UsilInstructionType.Subtract:
			case UsilInstructionType.Multiply:
			case UsilInstructionType.Divide:
			case UsilInstructionType.MultiplyAdd:
			case UsilInstructionType.And:
			case UsilInstructionType.Or:
			case UsilInstructionType.Xor:
			case UsilInstructionType.Not:
			case UsilInstructionType.ShiftLeft:
			case UsilInstructionType.ShiftRight:
			case UsilInstructionType.Floor:
			case UsilInstructionType.Ceiling:
			case UsilInstructionType.Round:
			case UsilInstructionType.Truncate:
			case UsilInstructionType.IntToFloat:
			case UsilInstructionType.UIntToFloat:
			case UsilInstructionType.FloatToInt:
			case UsilInstructionType.FloatToUInt:
			case UsilInstructionType.Minimum:
			case UsilInstructionType.Maximum:
			case UsilInstructionType.SquareRoot:
			case UsilInstructionType.SquareRootReciprocal:
			case UsilInstructionType.ToThePower:
			case UsilInstructionType.Logarithm2:
			case UsilInstructionType.Exponent2:
			case UsilInstructionType.Sine:
			case UsilInstructionType.Cosine:
			case UsilInstructionType.Reciprocal:
			case UsilInstructionType.Fractional:
			case UsilInstructionType.Remainder:
			case UsilInstructionType.BitReverse:
			case UsilInstructionType.CountBits:
			case UsilInstructionType.FirstBitLow:
			case UsilInstructionType.FirstBitHigh:
			case UsilInstructionType.FirstBitHighSigned:
			case UsilInstructionType.HalfToFloat:
			case UsilInstructionType.FloatToHalf:
			case UsilInstructionType.DerivativeRenderTargetX:
			case UsilInstructionType.DerivativeRenderTargetY:
			case UsilInstructionType.DerivativeRenderTargetXCoarse:
			case UsilInstructionType.DerivativeRenderTargetYCoarse:
			case UsilInstructionType.DerivativeRenderTargetXFine:
			case UsilInstructionType.DerivativeRenderTargetYFine:
			case UsilInstructionType.Equal:
			case UsilInstructionType.NotEqual:
			case UsilInstructionType.LessThan:
			case UsilInstructionType.LessThanOrEqual:
			case UsilInstructionType.GreaterThan:
			case UsilInstructionType.GreaterThanOrEqual:
				return HasValueSource(instruction);
			case UsilInstructionType.DotProduct2:
			case UsilInstructionType.DotProduct3:
			case UsilInstructionType.DotProduct4:
				return true;
			case UsilInstructionType.Sample:
			case UsilInstructionType.SampleLODBias:
			case UsilInstructionType.SampleComparison:
			case UsilInstructionType.SampleComparisonLODZero:
			case UsilInstructionType.SampleLOD:
			case UsilInstructionType.SampleDerivative:
			case UsilInstructionType.Gather:
			case UsilInstructionType.GatherComparison:
			case UsilInstructionType.LoadResource:
			case UsilInstructionType.LoadResourceMultisampled:
				// Read-only resources only: a view can change between the original position and the read.
				return instruction.SrcOperands.Count > 1 && instruction.SrcOperands[1].OperandType == UsilOperandType.ResourceRegister;
			case UsilInstructionType.Intrinsic:
				return instruction.Intrinsic is { } intrinsic && intrinsic.ResultKind is not null && intrinsic.RequiredFeature is null
					&& intrinsic.WideResult == UsilWideKind.None && intrinsic.WideArguments is null
					&& (dest.Mask.Length == 1 || intrinsic.ResultComponents > 1 || IsElementwiseTemplate(intrinsic));
			default:
				return false;
		}
	}

	/// <summary>
	/// The number of components of the expression of an inlined instruction: one for dot products and other scalar
	/// results, otherwise one per destination component.
	/// </summary>
	public static int GetExpressionWidth(UsilInstruction instruction)
	{
		return instruction.InstructionType is UsilInstructionType.DotProduct2 or UsilInstructionType.DotProduct3 or UsilInstructionType.DotProduct4
			? 1
			: instruction.DestOperand?.Mask.Length ?? 1;
	}

	/// <summary>
	/// Whether the writer of <paramref name="instruction"/> reads source <paramref name="index"/> exactly once, in one
	/// statement, as an ordinary value, so an expression can take its place.
	/// </summary>
	public static bool CanReadInline(UsilInstruction instruction, int index)
	{
		if (instruction.Commented || instruction.ElementLocal is not null || index < 0 || index >= instruction.SrcOperands.Count
			|| instruction.DestOperand is { LaneStorage: not null } or { ArrayRelative: not null })
		{
			return false;
		}
		switch (instruction.InstructionType)
		{
			case UsilInstructionType.Move:
			case UsilInstructionType.MoveConditional:
			case UsilInstructionType.Add:
			case UsilInstructionType.Subtract:
			case UsilInstructionType.Multiply:
			case UsilInstructionType.Divide:
			case UsilInstructionType.MultiplyAdd:
			case UsilInstructionType.And:
			case UsilInstructionType.Or:
			case UsilInstructionType.Xor:
			case UsilInstructionType.Not:
			case UsilInstructionType.ShiftLeft:
			case UsilInstructionType.ShiftRight:
			case UsilInstructionType.Floor:
			case UsilInstructionType.Ceiling:
			case UsilInstructionType.Round:
			case UsilInstructionType.Truncate:
			case UsilInstructionType.IntToFloat:
			case UsilInstructionType.UIntToFloat:
			case UsilInstructionType.FloatToInt:
			case UsilInstructionType.FloatToUInt:
			case UsilInstructionType.Minimum:
			case UsilInstructionType.Maximum:
			case UsilInstructionType.SquareRoot:
			case UsilInstructionType.SquareRootReciprocal:
			case UsilInstructionType.ToThePower:
			case UsilInstructionType.Logarithm2:
			case UsilInstructionType.Exponent2:
			case UsilInstructionType.Sine:
			case UsilInstructionType.Cosine:
			case UsilInstructionType.Reciprocal:
			case UsilInstructionType.Fractional:
			case UsilInstructionType.Remainder:
			case UsilInstructionType.BitReverse:
			case UsilInstructionType.CountBits:
			case UsilInstructionType.FirstBitLow:
			case UsilInstructionType.FirstBitHigh:
			case UsilInstructionType.FirstBitHighSigned:
			case UsilInstructionType.HalfToFloat:
			case UsilInstructionType.FloatToHalf:
			case UsilInstructionType.DerivativeRenderTargetX:
			case UsilInstructionType.DerivativeRenderTargetY:
			case UsilInstructionType.DerivativeRenderTargetXCoarse:
			case UsilInstructionType.DerivativeRenderTargetYCoarse:
			case UsilInstructionType.DerivativeRenderTargetXFine:
			case UsilInstructionType.DerivativeRenderTargetYFine:
			case UsilInstructionType.DotProduct2:
			case UsilInstructionType.DotProduct3:
			case UsilInstructionType.DotProduct4:
			case UsilInstructionType.Equal:
			case UsilInstructionType.NotEqual:
			case UsilInstructionType.LessThan:
			case UsilInstructionType.LessThanOrEqual:
			case UsilInstructionType.GreaterThan:
			case UsilInstructionType.GreaterThanOrEqual:
				return true;
			case UsilInstructionType.IfTrue:
			case UsilInstructionType.IfFalse:
			case UsilInstructionType.Switch:
				return index == 0;
			case UsilInstructionType.Sample:
			case UsilInstructionType.SampleLODBias:
			case UsilInstructionType.SampleComparison:
			case UsilInstructionType.SampleComparisonLODZero:
			case UsilInstructionType.SampleLOD:
			case UsilInstructionType.SampleDerivative:
			case UsilInstructionType.Gather:
			case UsilInstructionType.GatherComparison:
				// The address and the extra values (bias, level, reference, gradients); not the resource, the sampler or the channel.
				return index == 0 || index >= 3;
			case UsilInstructionType.LoadResource:
			case UsilInstructionType.LoadResourceMultisampled:
				return index is 0 or 2;
			case UsilInstructionType.StoreUavTyped:
				return index is 1 or 2;
			case UsilInstructionType.Intrinsic:
				return instruction.Intrinsic is { } intrinsic && intrinsic.WideArguments is null && intrinsic.WideResult == UsilWideKind.None
					&& !(intrinsic.IsResourceMethod && index == 0) && !(intrinsic.ReadsInputAttribute && index == (intrinsic.IsResourceMethod ? 1 : 0))
					&& (intrinsic.Template is null || IsCallArgument(intrinsic.Template, index));
			default:
				return false;
		}
	}

	/// <summary>
	/// Whether an instruction has a source that is not an immediate, so its value has one component per destination
	/// component; an operation on immediates only is written as a scalar when its lanes are equal.
	/// </summary>
	private static bool HasValueSource(UsilInstruction instruction)
	{
		int first = instruction.InstructionType == UsilInstructionType.MoveConditional ? 1 : 0;
		for (int i = first; i < instruction.SrcOperands.Count; i++)
		{
			if (!instruction.SrcOperands[i].IsImmediate)
			{
				return true;
			}
		}
		return false;
	}

	/// <summary>
	/// Whether an intrinsic is a call with a template that returns one component per destination component, as the
	/// readability passes create them.
	/// </summary>
	private static bool IsElementwiseTemplate(UsilIntrinsic intrinsic)
	{
		return intrinsic.Template is not null && intrinsic.ResultComponents == 1 && intrinsic.Name is "mul" or "normalize" or "lerp" or "pow";
	}

	/// <summary>
	/// Whether the placeholder of argument <paramref name="index"/> appears once in a template, as a whole function
	/// argument, so an expression in its place keeps its meaning without parentheses.
	/// </summary>
	private static bool IsCallArgument(string template, int index)
	{
		string placeholder = $"{{{index}}}";
		int position = template.IndexOf(placeholder, StringComparison.Ordinal);
		if (position <= 0 || template.IndexOf(placeholder, position + 1, StringComparison.Ordinal) >= 0)
		{
			return false;
		}
		int after = position + placeholder.Length;
		bool openBefore = template[position - 1] == '(' || (position > 1 && template[position - 2] == ',' && template[position - 1] == ' ');
		bool closeAfter = after < template.Length && template[after] is ')' or ',';
		return openBefore && closeAfter;
	}
}
