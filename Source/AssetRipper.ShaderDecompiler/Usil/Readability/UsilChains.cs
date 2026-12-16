namespace AssetRipper.ShaderDecompiler.Usil.Readability;

/// <summary>
/// Checks shared by the passes that merge a chain of instructions into one: the links between the instructions, the
/// values their other operands read and the result of each merge.
/// </summary>
internal static class UsilChains
{
	/// <summary>
	/// Whether <paramref name="link"/> reads exactly the result of instruction <paramref name="previous"/>: every lane of the
	/// operand reads, in order, the component the previous instruction writes at the same position, and no other definition
	/// reaches it.
	/// </summary>
	public static bool ReadsResultOf(UsilDefUse defUse, UsilOperand link, int previous)
	{
		UsilOperand? dest = defUse.Instructions[previous].DestOperand;
		if (dest is null || dest.OperandType != UsilOperandType.TempRegister || !IsPlainRegisterRead(link, UsilOperandType.TempRegister)
			|| link.RegisterIndex != dest.RegisterIndex || link.Mask.Length != dest.Mask.Length)
		{
			return false;
		}
		for (int lane = 0; lane < link.Mask.Length; lane++)
		{
			if (link.Mask[lane] != dest.Mask[lane] || !defUse.IsOnlyDefinition(link, lane, previous, dest.Mask[lane]))
			{
				return false;
			}
		}
		return true;
	}

	/// <summary>
	/// Whether <paramref name="link"/> reads one component of the scalar result of instruction <paramref name="previous"/> in
	/// every lane, as <c>r0.www</c> reads the result of <c>rsq r0.w</c>.
	/// </summary>
	public static bool ReadsScalarResultOf(UsilDefUse defUse, UsilOperand link, int previous)
	{
		UsilOperand? dest = defUse.Instructions[previous].DestOperand;
		if (dest is null || dest.OperandType != UsilOperandType.TempRegister || dest.Mask.Length != 1
			|| !IsPlainRegisterRead(link, UsilOperandType.TempRegister) || link.RegisterIndex != dest.RegisterIndex)
		{
			return false;
		}
		for (int lane = 0; lane < link.Mask.Length; lane++)
		{
			if (link.Mask[lane] != dest.Mask[0] || !defUse.IsOnlyDefinition(link, lane, previous, dest.Mask[0]))
			{
				return false;
			}
		}
		return true;
	}

	/// <summary>
	/// Whether every read of the result of instruction <paramref name="index"/> is a lane of <paramref name="operand"/>, so
	/// the instruction can be removed once that operand no longer reads it.
	/// </summary>
	public static bool IsOnlyReadBy(UsilDefUse defUse, int index, UsilOperand operand)
	{
		bool any = false;
		foreach (UsilUse use in defUse.GetUses(index))
		{
			if (!ReferenceEquals(use.Operand, operand) || use.Nested)
			{
				return false;
			}
			any = true;
		}
		return any;
	}

	/// <summary>
	/// Whether an operand is a plain read of a register of <paramref name="type"/>: no modifiers, no relative index, no
	/// mixed storage.
	/// </summary>
	public static bool IsPlainRegisterRead(UsilOperand operand, UsilOperandType type)
	{
		return operand.OperandType == type && !operand.Negative && !operand.AbsoluteValue && operand.ArrayRelative is null
			&& operand.LaneStorage is null && operand.Children.Length == 0 && operand.Mask.Length > 0;
	}

	/// <summary>
	/// Whether an operand can be read at a later instruction of the same block instead: a register, constant buffer or
	/// immediate read, with no parts and no mixed storage.
	/// </summary>
	public static bool IsMovableValue(UsilOperand operand)
	{
		if (operand.IsImmediate)
		{
			return true;
		}
		if (operand.LaneStorage is not null || operand.Children.Length > 0)
		{
			return false;
		}
		if (operand.ArrayRelative is { } relative && !IsMovableValue(relative))
		{
			return false;
		}
		return operand.OperandType is UsilOperandType.TempRegister or UsilOperandType.InputRegister or UsilOperandType.ConstantBuffer;
	}

	/// <summary>
	/// Whether two operands are the same read: same register, components, modifiers, index and storage.
	/// </summary>
	public static bool AreSameRead(UsilOperand first, UsilOperand second)
	{
		if (first.OperandType != second.OperandType || first.RegisterIndex != second.RegisterIndex || first.ArrayIndex != second.ArrayIndex
			|| first.Negative != second.Negative || first.AbsoluteValue != second.AbsoluteValue || first.IntegerStorage != second.IntegerStorage
			|| first.ValueKind != second.ValueKind || first.MetadataNameAssigned != second.MetadataNameAssigned
			|| !string.Equals(first.MetadataName, second.MetadataName, StringComparison.Ordinal)
			|| first.LaneStorage is not null || second.LaneStorage is not null || first.Children.Length > 0 || second.Children.Length > 0
			|| !first.Mask.AsSpan().SequenceEqual(second.Mask))
		{
			return false;
		}
		if (first.IsImmediate)
		{
			return first.ImmInt.AsSpan().SequenceEqual(second.ImmInt) && BitsEqual(first.ImmFloat, second.ImmFloat);
		}
		if (first.ArrayRelative is null || second.ArrayRelative is null)
		{
			return first.ArrayRelative is null && second.ArrayRelative is null;
		}
		return AreSameRead(first.ArrayRelative, second.ArrayRelative);
	}

	/// <summary>
	/// Whether two reads of the same register at instructions <paramref name="firstIndex"/> and <paramref name="secondIndex"/>
	/// of one block read the same values: the same read, and no instruction between them writes what it reads.
	/// </summary>
	public static bool ReadSameValue(UsilDefUse defUse, UsilOperand first, int firstIndex, UsilOperand second, int secondIndex)
	{
		if (!AreSameRead(first, second))
		{
			return false;
		}
		int start = Math.Min(firstIndex, secondIndex);
		int end = Math.Max(firstIndex, secondIndex);
		return defUse.InSameBlock(start, end) && IsUnchanged(defUse.Instructions, first, start, end);
	}

	/// <summary>
	/// Whether no instruction from <paramref name="start"/> to before <paramref name="end"/> writes a register that
	/// <paramref name="read"/> reads, so the read gives the same value at <paramref name="end"/> as at <paramref name="start"/>.
	/// </summary>
	/// <remarks>
	/// The instruction at <paramref name="start"/> is included: it writes its result after reading its sources, so a value
	/// it overwrites is not the one a later read sees.
	/// </remarks>
	public static bool IsUnchanged(List<UsilInstruction> instructions, UsilOperand read, int start, int end)
	{
		for (int i = start; i < end; i++)
		{
			if (instructions[i].DestOperand is { } dest && Overlaps(dest, read))
			{
				return false;
			}
		}
		return true;
	}

	/// <summary>
	/// Whether <paramref name="operand"/>, read at instruction <paramref name="readIndex"/>, gives the same value when it is
	/// read at instruction <paramref name="newIndex"/> of the same block instead, once the instructions in
	/// <paramref name="removed"/> are gone.
	/// </summary>
	/// <remarks>
	/// The value the original read saw must not come from a removed instruction, and no instruction that stays may write
	/// what the operand reads before the new read. A removed instruction's write no longer happens, so it does not count:
	/// <c>log r0.x, r0.x</c> overwrites its own source, but once it is part of a rebuilt <c>pow(r0.x, y)</c> the register
	/// keeps the source.
	/// </remarks>
	/// <param name="defUse">The analysis; <paramref name="operand"/> must be one of its operands.</param>
	/// <param name="operand">The original read.</param>
	/// <param name="readIndex">The instruction that reads it.</param>
	/// <param name="newIndex">The instruction that will read it instead, at or after <paramref name="readIndex"/>.</param>
	/// <param name="removed">The instructions the rewrite removes.</param>
	public static bool IsPreservedAt(UsilDefUse defUse, UsilOperand operand, int readIndex, int newIndex, IReadOnlyCollection<int> removed)
	{
		if (operand.IsImmediate)
		{
			return true;
		}
		if (!IsMovableValue(operand) || newIndex < readIndex || !defUse.InSameBlock(readIndex, newIndex) || !IsReachedOnlyByKept(defUse, operand, removed))
		{
			return false;
		}
		for (int i = readIndex; i < newIndex; i++)
		{
			if (!removed.Contains(i) && defUse.Instructions[i].DestOperand is { } dest && Overlaps(dest, operand))
			{
				return false;
			}
		}
		return true;
	}

	/// <summary>
	/// Whether no definition that reaches a temporary register read of <paramref name="operand"/> (or of its relative index
	/// and parts) is one of <paramref name="removed"/>.
	/// </summary>
	private static bool IsReachedOnlyByKept(UsilDefUse defUse, UsilOperand operand, IReadOnlyCollection<int> removed)
	{
		if (operand.ArrayRelative is { } relative && !IsReachedOnlyByKept(defUse, relative, removed))
		{
			return false;
		}
		foreach (UsilOperand child in operand.Children)
		{
			if (!IsReachedOnlyByKept(defUse, child, removed))
			{
				return false;
			}
		}
		if (operand.OperandType != UsilOperandType.TempRegister)
		{
			return true;
		}
		for (int lane = 0; lane < operand.Mask.Length; lane++)
		{
			if (defUse.GetReachingDefinitions(operand, lane) is not { } definitions || definitions.Any(d => removed.Contains(d / 4)))
			{
				return false;
			}
		}
		return true;
	}

	/// <summary>
	/// Whether writing <paramref name="dest"/> can change a value <paramref name="read"/> reads, including its relative
	/// index and parts.
	/// </summary>
	public static bool Overlaps(UsilOperand dest, UsilOperand read)
	{
		if (read.ArrayRelative is { } relative && Overlaps(dest, relative))
		{
			return true;
		}
		foreach (UsilOperand child in read.Children)
		{
			if (Overlaps(dest, child))
			{
				return true;
			}
		}
		if (dest.OperandType != read.OperandType || dest.RegisterIndex != read.RegisterIndex)
		{
			return false;
		}
		switch (read.OperandType)
		{
			case UsilOperandType.TempRegister:
			case UsilOperandType.InputRegister:
			case UsilOperandType.OutputRegister:
				foreach (int component in read.Mask)
				{
					if (dest.Mask.Contains(component))
					{
						return true;
					}
				}
				return false;
			case UsilOperandType.ImmediateInt:
			case UsilOperandType.ImmediateFloat:
			case UsilOperandType.ConstantBuffer:
			case UsilOperandType.ResourceRegister:
			case UsilOperandType.SamplerRegister:
				return false;
			default:
				// Arrays and other storage: any write to the same register may change the value.
				return true;
		}
	}

	/// <summary>
	/// Whether an instruction computes a float value from its operands only, without integer arithmetic or saturate.
	/// </summary>
	/// <param name="instruction">The instruction.</param>
	/// <param name="type">The operation it must have.</param>
	/// <param name="tempDestination">Whether the destination must be a temporary register; otherwise an output register is
	/// allowed too, for the last instruction of a chain.</param>
	/// <param name="allowSaturate">Whether the instruction may saturate its result, for the last instruction of a chain,
	/// whose call keeps it.</param>
	public static bool IsPlainFloatOperation(UsilInstruction instruction, UsilInstructionType type, bool tempDestination = true, bool allowSaturate = false)
	{
		return instruction.InstructionType == type && !instruction.IsIntVariant && !instruction.IsIntUnsigned && (allowSaturate || !instruction.Saturate)
			&& !instruction.Commented && instruction.DestOperand is { ArrayRelative: null, LaneStorage: null } dest
			&& (dest.OperandType == UsilOperandType.TempRegister || (!tempDestination && dest.OperandType == UsilOperandType.OutputRegister))
			&& !dest.Negative && !dest.AbsoluteValue && dest.Mask.Length > 0;
	}

	/// <summary>
	/// Creates the instruction that calls <paramref name="intrinsic"/> with <paramref name="sources"/> and writes the
	/// destination of <paramref name="last"/>, the instruction it replaces.
	/// </summary>
	/// <remarks>
	/// The saturate of the replaced instruction is kept by writing the call inside <c>saturate</c>.
	/// </remarks>
	public static UsilInstruction CreateCall(UsilInstruction last, string name, string? template, UsilOperand[] sources)
	{
		sources = [.. sources.Select(Scalarize)];
		UsilValueKind[] kinds = new UsilValueKind[sources.Length];
		Array.Fill(kinds, UsilValueKind.Float);
		string callTemplate = template ?? $"{name}({string.Join(", ", Enumerable.Range(0, sources.Length).Select(i => $"{{{i}}}"))})";
		if (last.Saturate)
		{
			callTemplate = $"saturate({callTemplate})";
		}
		UsilIntrinsic intrinsic = new(name, UsilValueKind.Float, kinds);
		intrinsic.Template = callTemplate;
		UsilInstruction call = new();
		call.InstructionType = UsilInstructionType.Intrinsic;
		call.Intrinsic = intrinsic;
		call.DestOperand = last.DestOperand;
		call.SrcOperands = [.. sources];
		return call;
	}

	/// <summary>
	/// An immediate whose lanes are all the same value as one lane, which HLSL functions broadcast; other operands as they are.
	/// </summary>
	private static UsilOperand Scalarize(UsilOperand operand)
	{
		if (operand.OperandType == UsilOperandType.ImmediateFloat && operand.ImmFloat.Length > 1
			&& operand.ImmFloat.All(v => BitConverter.SingleToInt32Bits(v) == BitConverter.SingleToInt32Bits(operand.ImmFloat[0])))
		{
			UsilOperand scalar = new(operand);
			scalar.ImmFloat = [operand.ImmFloat[0]];
			scalar.Mask = [0];
			return scalar;
		}
		return operand;
	}

	/// <summary>
	/// Removes the instructions set to null by a pass.
	/// </summary>
	public static void Compact(List<UsilInstruction?> instructions, List<UsilInstruction> target)
	{
		target.Clear();
		foreach (UsilInstruction? instruction in instructions)
		{
			if (instruction is not null)
			{
				target.Add(instruction);
			}
		}
	}

	private static bool BitsEqual(float[] first, float[] second)
	{
		if (first.Length != second.Length)
		{
			return false;
		}
		for (int i = 0; i < first.Length; i++)
		{
			if (BitConverter.SingleToInt32Bits(first[i]) != BitConverter.SingleToInt32Bits(second[i]))
			{
				return false;
			}
		}
		return true;
	}
}
