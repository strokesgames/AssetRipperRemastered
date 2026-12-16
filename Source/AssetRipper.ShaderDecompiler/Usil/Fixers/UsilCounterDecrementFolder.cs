namespace AssetRipper.ShaderDecompiler.Usil.Fixers;

/// <summary>
/// Folds the count a converted program computes back from a <c>DecrementCounter</c> into the counter instruction itself.
/// </summary>
/// <remarks>
/// <para>
/// Graphics APIs without counter instructions decrement the hidden counter of a structured buffer with an atomic addition of
/// -1, which returns the count before the change, and HLSLcc subtracts 1 from it to get the index <c>imm_atomic_consume</c>
/// returned. <c>DecrementCounter</c> returns the count after the change, so a converter writes the atomic's result as that
/// plus 1, and the program then subtracts 1 again: <c>a = DecrementCounter(); b = a + 1; c = b - 1</c>. Since integer
/// addition wraps, <c>c</c> is <c>a</c>; this pass makes the counter instruction write <c>c</c> directly and removes the
/// addition and the subtraction, so that the loads of a consumed element read the counter's result, which is the shape
/// <see cref="UsilCounterBufferResolver"/> turns into <c>Consume</c>.
/// </para>
/// <para>
/// The reaching definitions prove the shape: the addition is the only reader of the counter's result, the subtraction (or an
/// addition of -1) the only reader of the addition's, all three are in one block, and no other instruction between the counter
/// and the subtraction reads or writes the component the subtraction writes.
/// </para>
/// </remarks>
internal static class UsilCounterDecrementFolder
{
	/// <summary>
	/// Folds every decrement in <paramref name="instructions"/> that has the shape.
	/// </summary>
	public static void Apply(List<UsilInstruction> instructions)
	{
		while (instructions.Any(i => i.InstructionType == UsilInstructionType.DecrementCounter)
			&& UsilReachingDefinitions.Analyze(instructions) is { } definitions
			&& FindFold(instructions, definitions) is { } fold)
		{
			UsilInstruction counter = instructions[fold.Counter];
			counter.DestOperand = new UsilOperand(instructions[fold.Subtraction].DestOperand!);
			instructions.RemoveAt(fold.Subtraction);
			instructions.RemoveAt(fold.Addition);
		}
	}

	/// <summary>
	/// The positions of the first counter instruction that can be folded, with its addition and subtraction.
	/// </summary>
	private static (int Counter, int Addition, int Subtraction)? FindFold(List<UsilInstruction> instructions, UsilReachingDefinitions definitions)
	{
		Dictionary<UsilOperand, int> readers = new(ReferenceEqualityComparer.Instance);
		for (int i = 0; i < instructions.Count; i++)
		{
			foreach (UsilOperand source in instructions[i].SrcOperands)
			{
				readers[source] = i;
			}
		}
		for (int c = 0; c < instructions.Count; c++)
		{
			UsilInstruction counter = instructions[c];
			if (counter.InstructionType != UsilInstructionType.DecrementCounter || !IsScalarTemporary(counter.DestOperand))
			{
				continue;
			}
			if (FindOnlyReader(instructions, definitions, readers, UsilReachingDefinitions.GetDefinition(c, counter.DestOperand!.Mask[0]), 1) is not { } addition
				|| FindOnlyReader(instructions, definitions, readers, UsilReachingDefinitions.GetDefinition(addition, instructions[addition].DestOperand!.Mask[0]), -1) is not { } subtraction
				|| addition < c || subtraction < addition
				|| !IsUntouchedBetween(instructions, c, subtraction, addition, instructions[subtraction].DestOperand!))
			{
				continue;
			}
			return (c, addition, subtraction);
		}
		return null;
	}

	/// <summary>
	/// The instruction that alone reads <paramref name="definition"/>, when it adds <paramref name="added"/> to it as an integer
	/// (a subtraction of 1 counts as adding -1) into one component of a temporary register.
	/// </summary>
	private static int? FindOnlyReader(List<UsilInstruction> instructions, UsilReachingDefinitions definitions, Dictionary<UsilOperand, int> readers, int definition, int added)
	{
		List<UsilOperand> reads = [.. definitions.Uses.Where(u => u.Value.Any(l => l.Contains(definition))).Select(u => u.Key)];
		if (reads is not [UsilOperand read] || !readers.TryGetValue(read, out int index))
		{
			return null;
		}
		UsilInstruction instruction = instructions[index];
		if (!instruction.IsIntVariant || instruction.Saturate || !IsScalarTemporary(instruction.DestOperand) || instruction.SrcOperands.Count != 2
			|| !ReferenceEquals(instruction.SrcOperands[0], read) || read is not { Mask.Length: 1, Negative: false, AbsoluteValue: false, ArrayRelative: null }
			|| definitions.Uses[read][0].Count != 1
			|| instruction.SrcOperands[1] is not { OperandType: UsilOperandType.ImmediateInt, Negative: false, AbsoluteValue: false, ImmInt: [int constant] })
		{
			return null;
		}
		bool adds = instruction.InstructionType switch
		{
			UsilInstructionType.Add => constant == added,
			UsilInstructionType.Subtract => constant == -added,
			_ => false,
		};
		return adds ? index : null;
	}

	/// <summary>
	/// Whether no instruction after <paramref name="first"/> and before <paramref name="last"/>, other than
	/// <paramref name="skipped"/>, leaves the block or reads or writes the component of <paramref name="target"/>.
	/// </summary>
	private static bool IsUntouchedBetween(List<UsilInstruction> instructions, int first, int last, int skipped, UsilOperand target)
	{
		for (int i = first + 1; i < last; i++)
		{
			if (i == skipped)
			{
				continue;
			}
			UsilInstruction instruction = instructions[i];
			if (UsilCounterBufferResolver.IsBlockBoundary(instruction.InstructionType)
				|| instruction.DestOperand is { } dest && (Touches(dest, target) || dest.ArrayRelative is { } relative && Touches(relative, target))
				|| instruction.SrcOperands.Any(s => Touches(s, target)))
			{
				return false;
			}
		}
		return true;
	}

	/// <summary>
	/// Whether <paramref name="operand"/>, or an operand nested in it, names the component of <paramref name="target"/>.
	/// </summary>
	private static bool Touches(UsilOperand operand, UsilOperand target)
	{
		if (operand.OperandType == UsilOperandType.TempRegister && operand.RegisterIndex == target.RegisterIndex
			&& (operand.ArrayRelative is not null || operand.Mask.Contains(target.Mask[0])))
		{
			return true;
		}
		return operand.ArrayRelative is { } relative && Touches(relative, target) || operand.Children.Any(c => Touches(c, target));
	}

	private static bool IsScalarTemporary(UsilOperand? operand)
	{
		return operand is { OperandType: UsilOperandType.TempRegister, Mask.Length: 1, ArrayRelative: null };
	}
}
