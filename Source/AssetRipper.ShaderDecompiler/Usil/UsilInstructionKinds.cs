namespace AssetRipper.ShaderDecompiler.Usil;

/// <summary>
/// The types an instruction reads its sources as and writes its result as.
/// </summary>
/// <remarks>
/// A null kind means the instruction copies bits without looking at them (moves and the value operands of a conditional move).
/// A move with a negated or absolute source, or with saturate, is a float operation, because DXBC applies those modifiers
/// to floats. The HLSL writer and the register storage analysis both use this table, so they agree on every instruction.
/// </remarks>
internal static class UsilInstructionKinds
{
	/// <summary>
	/// The type the destination receives, or null for a typeless copy.
	/// </summary>
	public static UsilValueKind? GetDestinationKind(UsilInstruction inst)
	{
		UsilValueKind arithmetic = GetArithmeticKind(inst);
		return inst.InstructionType switch
		{
			UsilInstructionType.Move or UsilInstructionType.MoveConditional => IsFloatCopy(inst) ? UsilValueKind.Float : null,
			UsilInstructionType.Add or UsilInstructionType.Subtract or UsilInstructionType.Multiply or UsilInstructionType.Divide
				or UsilInstructionType.MultiplyAdd or UsilInstructionType.Minimum or UsilInstructionType.Maximum
				or UsilInstructionType.ShiftLeft or UsilInstructionType.ShiftRight => arithmetic,
			UsilInstructionType.Remainder or UsilInstructionType.And or UsilInstructionType.Or or UsilInstructionType.Xor or UsilInstructionType.Not
				or UsilInstructionType.FloatToUInt or UsilInstructionType.BitFieldExtractUnsigned or UsilInstructionType.BitFieldInsert
				or UsilInstructionType.BitReverse or UsilInstructionType.CountBits or UsilInstructionType.FirstBitLow or UsilInstructionType.FirstBitHigh
				or UsilInstructionType.FirstBitHighFromMsb
				or UsilInstructionType.FloatToHalf or UsilInstructionType.LoadResourceRaw or UsilInstructionType.LoadResourceStructured => UsilValueKind.UInt,
			UsilInstructionType.FloatToInt or UsilInstructionType.BitFieldExtractSigned or UsilInstructionType.FirstBitHighSigned
				or UsilInstructionType.FirstBitHighSignedFromMsb => UsilValueKind.Int,
			UsilInstructionType.Equal or UsilInstructionType.NotEqual or UsilInstructionType.LessThan or UsilInstructionType.LessThanOrEqual
				or UsilInstructionType.GreaterThan or UsilInstructionType.GreaterThanOrEqual => UsilValueKind.UInt,
			UsilInstructionType.Sample or UsilInstructionType.SampleLODBias or UsilInstructionType.SampleLOD or UsilInstructionType.SampleComparison
				or UsilInstructionType.SampleComparisonLODZero or UsilInstructionType.SampleDerivative or UsilInstructionType.Gather
				or UsilInstructionType.GatherComparison or UsilInstructionType.LoadResource or UsilInstructionType.LoadResourceMultisampled
				or UsilInstructionType.LoadUavTyped
				=> inst.SrcOperands.Count > 1 ? inst.SrcOperands[1].ValueKind : UsilValueKind.Float,
			UsilInstructionType.ResourceDimensionInfo => inst.SrcOperands.Count > 2 && inst.SrcOperands[2].ImmInt.Length > 0 && inst.SrcOperands[2].ImmInt[0] == 2
				? UsilValueKind.UInt
				: UsilValueKind.Float,
			UsilInstructionType.SampleCountInfo => inst.IsIntUnsigned ? UsilValueKind.UInt : UsilValueKind.Float,
			UsilInstructionType.Intrinsic or UsilInstructionType.UavAtomic => inst.Intrinsic is { WideResult: not UsilWideKind.None }
				? UsilValueKind.UInt
				: Storage(inst.Intrinsic?.ResultKind ?? UsilValueKind.Float),
			UsilInstructionType.AtomicOperation => IsSignedAtomic(inst) ? UsilValueKind.Int : UsilValueKind.UInt,
			UsilInstructionType.IncrementCounter or UsilInstructionType.DecrementCounter or UsilInstructionType.BufferInfo => UsilValueKind.UInt,
			_ => UsilValueKind.Float,
		};
	}

	/// <summary>
	/// The storage of a value of <paramref name="kind"/>: booleans are kept as uint masks.
	/// </summary>
	private static UsilValueKind Storage(UsilValueKind kind)
	{
		return kind == UsilValueKind.Bool ? UsilValueKind.UInt : kind;
	}

	/// <summary>
	/// The type an intrinsic's source <paramref name="index"/> is read as.
	/// </summary>
	private static UsilValueKind IntrinsicSourceKind(UsilInstruction inst, int index)
	{
		if (inst.InstructionType == UsilInstructionType.UavAtomic)
		{
			// The view, then the address, then the values.
			if (index < 2)
			{
				return index == 0 ? UsilValueKind.Float : UsilValueKind.UInt;
			}
			index -= 2;
		}
		if (inst.Intrinsic is { } intrinsic && intrinsic.GetWideArgument(index) != UsilWideKind.None)
		{
			// The words of a 64-bit value are integers.
			return UsilValueKind.UInt;
		}
		IReadOnlyList<UsilValueKind> kinds = inst.Intrinsic?.ArgumentKinds ?? [];
		return index < kinds.Count ? Storage(kinds[index]) : UsilValueKind.Float;
	}

	/// <summary>
	/// The operation of an <see cref="UsilInstructionType.AtomicOperation"/>, from its last source operand.
	/// </summary>
	public static UsilAtomicOperation GetAtomicOperation(UsilInstruction inst)
	{
		UsilOperand? operation = inst.SrcOperands.Count > 0 ? inst.SrcOperands[^1] : null;
		return operation is { OperandType: UsilOperandType.ImmediateInt, ImmInt.Length: > 0 } ? (UsilAtomicOperation)operation.ImmInt[0] : UsilAtomicOperation.Add;
	}

	/// <summary>
	/// Whether an atomic operation compares signed integers (InterlockedMax and InterlockedMin on int).
	/// </summary>
	public static bool IsSignedAtomic(UsilInstruction inst)
	{
		return GetAtomicOperation(inst) is UsilAtomicOperation.MaxSigned or UsilAtomicOperation.MinSigned;
	}

	/// <summary>
	/// The type source <paramref name="index"/> is read as, or null for a typeless copy.
	/// </summary>
	public static UsilValueKind? GetSourceKind(UsilInstruction inst, int index)
	{
		UsilValueKind arithmetic = GetArithmeticKind(inst);
		switch (inst.InstructionType)
		{
			case UsilInstructionType.Move:
				return IsFloatCopy(inst) ? UsilValueKind.Float : null;
			case UsilInstructionType.MoveConditional:
				return index == 0 ? UsilValueKind.UInt : IsFloatCopy(inst) ? UsilValueKind.Float : null;
			case UsilInstructionType.Add:
			case UsilInstructionType.Subtract:
			case UsilInstructionType.Multiply:
			case UsilInstructionType.Divide:
			case UsilInstructionType.MultiplyAdd:
			case UsilInstructionType.Minimum:
			case UsilInstructionType.Maximum:
			case UsilInstructionType.Equal:
			case UsilInstructionType.NotEqual:
			case UsilInstructionType.LessThan:
			case UsilInstructionType.LessThanOrEqual:
			case UsilInstructionType.GreaterThan:
			case UsilInstructionType.GreaterThanOrEqual:
				return arithmetic;
			case UsilInstructionType.ShiftLeft:
			case UsilInstructionType.ShiftRight:
				return index == 0 ? arithmetic : UsilValueKind.UInt;
			case UsilInstructionType.Remainder:
			case UsilInstructionType.And:
			case UsilInstructionType.Or:
			case UsilInstructionType.Xor:
			case UsilInstructionType.Not:
			case UsilInstructionType.UIntToFloat:
			case UsilInstructionType.BitFieldExtractUnsigned:
			case UsilInstructionType.BitFieldInsert:
			case UsilInstructionType.BitReverse:
			case UsilInstructionType.CountBits:
			case UsilInstructionType.FirstBitLow:
			case UsilInstructionType.FirstBitHigh:
			case UsilInstructionType.FirstBitHighFromMsb:
			case UsilInstructionType.HalfToFloat:
			case UsilInstructionType.IfTrue:
			case UsilInstructionType.IfFalse:
				return UsilValueKind.UInt;
			case UsilInstructionType.IntToFloat:
			case UsilInstructionType.BitFieldExtractSigned:
			case UsilInstructionType.FirstBitHighSigned:
			case UsilInstructionType.FirstBitHighSignedFromMsb:
			case UsilInstructionType.Switch:
			case UsilInstructionType.Case:
				return UsilValueKind.Int;
			case UsilInstructionType.LoadResource:
			case UsilInstructionType.LoadResourceMultisampled:
				return index is 0 or 2 ? UsilValueKind.Int : UsilValueKind.Float;
			case UsilInstructionType.LoadResourceRaw:
			case UsilInstructionType.LoadResourceStructured:
				return UsilValueKind.UInt;
			case UsilInstructionType.LoadUavTyped:
				return index == 0 ? UsilValueKind.Int : UsilValueKind.Float;
			case UsilInstructionType.StoreUavTyped:
				return index switch
				{
					1 => UsilValueKind.Int,
					2 => inst.SrcOperands[0].ValueKind,
					_ => UsilValueKind.Float,
				};
			case UsilInstructionType.ResourceDimensionInfo:
				return index == 1 ? UsilValueKind.UInt : UsilValueKind.Float;
			case UsilInstructionType.Intrinsic:
			case UsilInstructionType.UavAtomic:
				return IntrinsicSourceKind(inst, index);
			case UsilInstructionType.SamplePosition:
			case UsilInstructionType.EvaluateAttributeAtSample:
				return index == 1 ? UsilValueKind.UInt : UsilValueKind.Float;
			case UsilInstructionType.EvaluateAttributeSnapped:
				return index == 1 ? UsilValueKind.Int : UsilValueKind.Float;
			case UsilInstructionType.StoreRaw:
			case UsilInstructionType.StoreStructured:
				return index == 0 ? UsilValueKind.Float : UsilValueKind.UInt;
			case UsilInstructionType.AtomicOperation:
				return index switch
				{
					0 => UsilValueKind.Float,
					1 => UsilValueKind.UInt,
					_ => IsSignedAtomic(inst) ? UsilValueKind.Int : UsilValueKind.UInt,
				};
			default:
				return UsilValueKind.Float;
		}
	}

	/// <summary>
	/// Whether a move applies float modifiers: saturate, or negation or absolute value on a copied value.
	/// </summary>
	public static bool IsFloatCopy(UsilInstruction inst)
	{
		if (inst.Saturate)
		{
			return true;
		}
		int first = inst.InstructionType == UsilInstructionType.MoveConditional ? 1 : 0;
		for (int i = first; i < inst.SrcOperands.Count; i++)
		{
			if (inst.SrcOperands[i].Negative || inst.SrcOperands[i].AbsoluteValue)
			{
				return true;
			}
		}
		return false;
	}

	/// <summary>
	/// The type an arithmetic instruction computes in, from its integer flags.
	/// </summary>
	public static UsilValueKind GetArithmeticKind(UsilInstruction inst)
	{
		if (inst.InstructionType is UsilInstructionType.Divide && inst.IsIntUnsigned)
		{
			return UsilValueKind.UInt;
		}
		if (!inst.IsIntVariant)
		{
			return UsilValueKind.Float;
		}
		return inst.IsIntUnsigned ? UsilValueKind.UInt : UsilValueKind.Int;
	}
}
