using System.Globalization;

namespace AssetRipper.ShaderDecompiler.Usil.Fixers;

/// <summary>
/// Merges the word loads that one multi-word load of a byte address buffer became back into that load.
/// </summary>
/// <remarks>
/// <para>
/// HLSLcc writes a DXBC <c>ld_raw</c> of up to four words at byte address <c>a</c> (a <c>Load2</c>, <c>Load3</c> or <c>Load4</c>)
/// as one load per word. The converter reads the words at <c>a</c>, <c>a + 4</c>, <c>a + 8</c> and <c>a + 12</c> again, one after
/// another, but the Direct3D compiler does not merge separate loads. When the loads of consecutive words follow each other in
/// one block, they become one load of all of them into a new register at the first load, and each original destination copies
/// its word from there at the place of its load.
/// </para>
/// <para>
/// The program reads the same values: the instructions between the loads only compute values, none writes memory, changes the
/// base address or leaves the block, so every word has the value the separate load would have read, and each destination is
/// written where it was before.
/// </para>
/// </remarks>
internal static class UsilRawLoadMerger
{
	/// <summary>
	/// Merges the runs of word loads of <paramref name="program"/>.
	/// </summary>
	public static void Apply(UShaderProgram program)
	{
		List<UsilInstruction> instructions = program.Instructions;
		int nextTemporary = -1;
		for (int i = 0; i < instructions.Count; i++)
		{
			if (!IsWordLoad(instructions[i], out UsilOperand? address, out UsilOperand? buffer) || Overlaps(instructions[i].DestOperand!, address))
			{
				continue;
			}
			List<(int Index, UsilOperand Destination)> words = FindWords(instructions, i, address, buffer);
			if (words.Count < 2)
			{
				continue;
			}
			int position = words[^1].Index;
			if (nextTemporary < 0)
			{
				nextTemporary = FindUnusedTemporary(program);
			}
			int register = nextTemporary++;
			program.Locals.Add(new UsilLocal("float4", UsilOperand.GetTypeShortForm(UsilOperandType.TempRegister) + register.ToString(CultureInfo.InvariantCulture), UsilLocalType.Vector4));
			int[] lanes = [.. Enumerable.Range(0, words.Count)];
			UsilInstruction first = instructions[i];
			UsilOperand merged = Operand(UsilOperandType.TempRegister, register, lanes);
			merged.ValueKind = UsilValueKind.UInt;
			first.DestOperand = merged;
			first.SrcOperands[1].Mask = lanes;
			for (int w = words.Count - 1; w >= 0; w--)
			{
				UsilInstruction copy = new();
				copy.InstructionType = UsilInstructionType.Move;
				copy.DestOperand = words[w].Destination;
				UsilOperand source = Operand(UsilOperandType.TempRegister, register, [w]);
				source.ValueKind = UsilValueKind.UInt;
				copy.SrcOperands.Add(source);
				if (w == 0)
				{
					instructions.Insert(i + 1, copy);
				}
				else
				{
					// The load of the word becomes the copy; the addition of its address stays and is left unused.
					instructions[words[w].Index] = copy;
				}
			}
			i = position;
		}
	}

	/// <summary>
	/// The loads of the words after the one the load at <paramref name="first"/> reads, in order: each must read the next word,
	/// at an address computed as the base address plus its offset after the previous load.
	/// </summary>
	private static List<(int Index, UsilOperand Destination)> FindWords(List<UsilInstruction> instructions, int first, UsilOperand address, UsilOperand buffer)
	{
		const int MaxDistance = 32;
		List<(int Index, UsilOperand Destination)> words = [(first, instructions[first].DestOperand!)];
		List<(UsilOperand Sum, int Offset)> sums = [];
		for (int j = first + 1; j < instructions.Count && j <= first + MaxDistance && words.Count < 4; j++)
		{
			UsilInstruction instruction = instructions[j];
			if (WritesMemoryOrLeavesTheBlock(instruction.InstructionType) || instruction.DestOperand is { } written && Overlaps(written, address))
			{
				break;
			}
			if (IsAddressAddition(instruction, address, out UsilOperand? sum, out int offset))
			{
				sums.RemoveAll(s => Overlaps(sum, s.Sum));
				sums.Add((sum, offset));
				continue;
			}
			if (instruction.DestOperand is { } destination)
			{
				sums.RemoveAll(s => Overlaps(destination, s.Sum));
			}
			if (IsWordLoad(instruction, out UsilOperand? nextAddress, out UsilOperand? nextBuffer) && SameRegister(nextBuffer, buffer)
				&& sums.FirstOrDefault(s => SameRegister(s.Sum, nextAddress)) is { Sum: not null } match)
			{
				if (match.Offset != words.Count * 4)
				{
					break;
				}
				words.Add((j, instruction.DestOperand!));
			}
		}
		return words;
	}

	/// <summary>
	/// Whether an instruction writes memory, synchronizes or changes the flow of control.
	/// </summary>
	private static bool WritesMemoryOrLeavesTheBlock(UsilInstructionType type)
	{
		return type is UsilInstructionType.StoreRaw or UsilInstructionType.StoreStructured or UsilInstructionType.StoreUavTyped
			or UsilInstructionType.AtomicOperation or UsilInstructionType.UavAtomic or UsilInstructionType.IncrementCounter
			or UsilInstructionType.DecrementCounter or UsilInstructionType.AppendElement or UsilInstructionType.AppendStructured
			or UsilInstructionType.ConsumeStructured or UsilInstructionType.Barrier or UsilInstructionType.Intrinsic
			or UsilInstructionType.IfTrue or UsilInstructionType.IfFalse or UsilInstructionType.Else or UsilInstructionType.EndIf
			or UsilInstructionType.Loop or UsilInstructionType.EndLoop or UsilInstructionType.Break or UsilInstructionType.Continue
			or UsilInstructionType.Return or UsilInstructionType.Switch or UsilInstructionType.Case or UsilInstructionType.Default
			or UsilInstructionType.EndSwitch or UsilInstructionType.Discard;
	}

	/// <summary>
	/// Whether an instruction loads one word of a byte address buffer into one lane.
	/// </summary>
	private static bool IsWordLoad(UsilInstruction instruction, [NotNullWhen(true)] out UsilOperand? address, [NotNullWhen(true)] out UsilOperand? buffer)
	{
		address = null;
		buffer = null;
		if (instruction.InstructionType != UsilInstructionType.LoadResourceRaw || instruction.SrcOperands.Count != 2
			|| instruction.DestOperand is not { OperandType: UsilOperandType.TempRegister, Mask.Length: 1 }
			|| instruction.SrcOperands[0] is not { OperandType: UsilOperandType.TempRegister or UsilOperandType.InputThreadID or UsilOperandType.InputThreadGroupID or UsilOperandType.InputThreadIDInGroup or UsilOperandType.InputThreadIDInGroupFlattened, Mask.Length: 1, Negative: false, AbsoluteValue: false, ArrayRelative: null }
			|| instruction.SrcOperands[1] is not { OperandType: UsilOperandType.UavRegister or UsilOperandType.ResourceRegister, Mask: [0], ArrayRelative: null })
		{
			return false;
		}
		address = instruction.SrcOperands[0];
		buffer = instruction.SrcOperands[1];
		return true;
	}

	/// <summary>
	/// Whether an instruction adds a constant number of bytes to <paramref name="address"/>.
	/// </summary>
	private static bool IsAddressAddition(UsilInstruction instruction, UsilOperand address, [NotNullWhen(true)] out UsilOperand? sum, out int offset)
	{
		sum = instruction.DestOperand;
		offset = instruction.SrcOperands.Count == 2 && instruction.SrcOperands[1] is { OperandType: UsilOperandType.ImmediateInt, ImmInt: [int value] } ? value : -1;
		return instruction.InstructionType == UsilInstructionType.Add && sum is { OperandType: UsilOperandType.TempRegister, Mask.Length: 1 } && offset is 4 or 8 or 12
			&& SameRegister(instruction.SrcOperands[0], address) && !instruction.SrcOperands[0].Negative && !instruction.SrcOperands[0].AbsoluteValue
			&& !Overlaps(sum, address);
	}

	/// <summary>
	/// Whether two operands read the same lane of the same register.
	/// </summary>
	private static bool SameRegister(UsilOperand a, UsilOperand b)
	{
		return a.OperandType == b.OperandType && a.RegisterIndex == b.RegisterIndex && a.Mask.SequenceEqual(b.Mask) && a.ArrayRelative is null && b.ArrayRelative is null;
	}

	/// <summary>
	/// Whether a written operand changes a lane another operand reads.
	/// </summary>
	private static bool Overlaps(UsilOperand written, UsilOperand read)
	{
		return written.OperandType == read.OperandType && written.RegisterIndex == read.RegisterIndex && written.Mask.Intersect(read.Mask).Any();
	}

	private static int FindUnusedTemporary(UShaderProgram program)
	{
		int highest = -1;
		foreach (UsilInstruction instruction in program.Instructions)
		{
			foreach (UsilOperand? operand in instruction.SrcOperands.Append(instruction.DestOperand))
			{
				highest = Math.Max(highest, HighestTemporary(operand));
			}
		}
		foreach (UsilLocal local in program.Locals)
		{
			string prefix = UsilOperand.GetTypeShortForm(UsilOperandType.TempRegister);
			if (local.Name.StartsWith(prefix, StringComparison.Ordinal) && int.TryParse(local.Name.AsSpan(prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out int index))
			{
				highest = Math.Max(highest, index);
			}
		}
		return highest + 1;
	}

	private static int HighestTemporary(UsilOperand? operand)
	{
		if (operand is null)
		{
			return -1;
		}
		int highest = operand.OperandType == UsilOperandType.TempRegister ? operand.RegisterIndex : -1;
		highest = Math.Max(highest, HighestTemporary(operand.ArrayRelative));
		foreach (UsilOperand child in operand.Children)
		{
			highest = Math.Max(highest, HighestTemporary(child));
		}
		return highest;
	}

	private static UsilOperand Operand(UsilOperandType type, int register, int[] mask)
	{
		UsilOperand operand = new();
		operand.OperandType = type;
		operand.RegisterIndex = register;
		operand.Mask = mask;
		return operand;
	}
}
