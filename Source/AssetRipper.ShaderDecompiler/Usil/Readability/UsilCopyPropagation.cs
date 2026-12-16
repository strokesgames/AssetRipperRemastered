using AssetRipper.ShaderDecompiler.Blobs;

namespace AssetRipper.ShaderDecompiler.Usil.Readability;

/// <summary>
/// Replaces the one read of a copied register with the copy's source, and removes the copy: <c>tmp1 = tmp0;
/// out0 = tmp1 * 2.0</c> becomes <c>out0 = tmp0 * 2.0</c>, and a negated copy becomes a negated read.
/// </summary>
/// <remarks>
/// <para>
/// Converters from SSA programs (SPIR-V, DXIL) write many copies between registers. A copy is propagated only when its
/// value is read by exactly one operand of a later instruction of the same block, which reads nothing else, and nothing in
/// between writes what the copy reads. The read then takes the copy's source with both reads' modifiers combined, which
/// is the same value: a register read has no side effects.
/// </para>
/// <para>
/// A copy with a negation or absolute value is a float operation, so its source is only moved into a read that reads a
/// float. A copy without modifiers moves bits, so the read takes the source's storage and converts it as it converted
/// the copy.
/// </para>
/// </remarks>
internal sealed class UsilCopyPropagation : IUsilOptimizer
{
	/// <inheritdoc/>
	public bool Run(UShaderProgram shader, ShaderParameters shaderParameters)
	{
		UsilDefUse? defUse = UsilDefUse.Analyze(shader.Instructions);
		if (defUse is null)
		{
			return false;
		}
		List<UsilInstruction> instructions = shader.Instructions;
		List<UsilInstruction?> result = [.. instructions];
		// The reads that replaced copies, by the copy they replaced, so a chain of copies reads the first source.
		Dictionary<UsilOperand, (int Index, UsilOperand Source)> replaced = new(ReferenceEqualityComparer.Instance);
		bool changed = false;
		for (int i = 0; i < instructions.Count; i++)
		{
			UsilInstruction copy = instructions[i];
			if (defUse.IsInCompilerChosenBranch(i) || !IsCopy(copy) || !TryFindReader(defUse, i, out int reader, out int sourceIndex))
			{
				continue;
			}
			UsilInstruction readerInstruction = instructions[reader];
			UsilOperand read = readerInstruction.SrcOperands[sourceIndex];
			UsilOperand source = copy.SrcOperands[0];
			int sourceAt = i;
			if (replaced.TryGetValue(source, out (int Index, UsilOperand Source) earlier))
			{
				// The copy's own source already reads an earlier copy's source, which must stay unchanged until the reader.
				sourceAt = earlier.Index;
			}
			bool floatCopy = UsilInstructionKinds.IsFloatCopy(copy);
			if ((floatCopy && UsilInstructionKinds.GetSourceKind(readerInstruction, sourceIndex) != UsilValueKind.Float)
				|| !UsilChains.IsUnchanged(instructions, source, sourceAt + 1, reader)
				|| (sourceAt != i && !UsilChains.IsUnchanged(instructions, source, i + 1, reader))
				|| Compose(read, copy) is not { } combined)
			{
				continue;
			}
			readerInstruction.SrcOperands[sourceIndex] = combined;
			replaced[combined] = (sourceAt, combined);
			result[i] = null;
			changed = true;
		}
		if (changed)
		{
			UsilChains.Compact(result, instructions);
		}
		return changed;
	}

	/// <summary>
	/// Whether an instruction copies one register, constant or immediate to a temporary register, with modifiers at most.
	/// </summary>
	private static bool IsCopy(UsilInstruction instruction)
	{
		if (instruction.InstructionType != UsilInstructionType.Move || instruction.Saturate || instruction.Commented || instruction.ElementLocal is not null
			|| instruction.SrcOperands.Count != 1
			|| instruction.DestOperand is not { OperandType: UsilOperandType.TempRegister, ArrayRelative: null, LaneStorage: null, Negative: false, AbsoluteValue: false } dest)
		{
			return false;
		}
		UsilOperand source = instruction.SrcOperands[0];
		if (source.IsImmediate)
		{
			// An immediate of one value per destination component.
			return source.GetValueCount() == dest.Mask.Length;
		}
		return source.Mask.Length == dest.Mask.Length && UsilChains.IsMovableValue(source) && !source.MetadataNameAssigned
			&& source.OperandType is UsilOperandType.TempRegister or UsilOperandType.InputRegister or UsilOperandType.ConstantBuffer;
	}

	/// <summary>
	/// Finds the one top-level source operand that reads the copy's value.
	/// </summary>
	private static bool TryFindReader(UsilDefUse defUse, int index, out int reader, out int sourceIndex)
	{
		reader = -1;
		sourceIndex = -1;
		UsilOperand? operand = null;
		UsilOperand dest = defUse.Instructions[index].DestOperand!;
		foreach (UsilUse use in defUse.GetUses(index))
		{
			if (use.Nested || (operand is not null && !ReferenceEquals(operand, use.Operand)))
			{
				return false;
			}
			operand = use.Operand;
			reader = use.InstructionIndex;
		}
		if (operand is null || reader <= index || !defUse.InSameBlock(index, reader) || operand.LaneStorage is not null || operand.ArrayRelative is not null
			|| defUse.Instructions[reader].Commented)
		{
			return false;
		}
		for (int lane = 0; lane < operand.Mask.Length; lane++)
		{
			int component = operand.Mask[lane];
			if (!dest.Mask.Contains(component) || !defUse.IsOnlyDefinition(operand, lane, index, component))
			{
				return false;
			}
		}
		UsilOperand found = operand;
		UsilInstruction readerInstruction = defUse.Instructions[reader];
		sourceIndex = readerInstruction.SrcOperands.FindIndex(source => ReferenceEquals(source, found));
		return sourceIndex >= 0 && !ReadsAttribute(readerInstruction, sourceIndex);
	}

	/// <summary>
	/// Whether an instruction evaluates the input attribute that source <paramref name="index"/> names, which for a copy of
	/// an input is not the same as evaluating the copied value.
	/// </summary>
	private static bool ReadsAttribute(UsilInstruction instruction, int index)
	{
		return instruction.InstructionType is UsilInstructionType.EvaluateAttributeCentroid or UsilInstructionType.EvaluateAttributeAtSample
			or UsilInstructionType.EvaluateAttributeSnapped
			|| (instruction.InstructionType == UsilInstructionType.Intrinsic && instruction.Intrinsic is { ReadsInputAttribute: true } intrinsic
				&& index == (intrinsic.IsResourceMethod ? 1 : 0));
	}

	/// <summary>
	/// The read of the copy's source that gives what <paramref name="read"/> read from the copy: its components selected
	/// through the copy, with the modifiers of both reads combined.
	/// </summary>
	private static UsilOperand? Compose(UsilOperand read, UsilInstruction copy)
	{
		UsilOperand dest = copy.DestOperand!;
		UsilOperand source = copy.SrcOperands[0];
		int[] positions = [.. read.Mask.Select(c => Array.IndexOf(dest.Mask, c))];
		if (positions.Any(p => p < 0))
		{
			return null;
		}
		UsilOperand combined = new(source);
		if (source.OperandType == UsilOperandType.ImmediateFloat)
		{
			combined.ImmFloat = [.. positions.Select(p => source.ImmFloat[source.ImmFloat.Length == 1 ? 0 : p])];
			combined.Mask = [.. Enumerable.Range(0, positions.Length)];
		}
		else if (source.OperandType == UsilOperandType.ImmediateInt)
		{
			combined.ImmInt = [.. positions.Select(p => source.ImmInt[source.ImmInt.Length == 1 ? 0 : p])];
			combined.Mask = [.. Enumerable.Range(0, positions.Length)];
		}
		else
		{
			combined.Mask = [.. positions.Select(p => source.Mask[p])];
		}
		combined.InlinedDefinition = null;
		if (read.AbsoluteValue)
		{
			// |(-|x|)| is |x|: the outer absolute value hides the copy's modifiers.
			if (combined.IsImmediate)
			{
				return null;
			}
			combined.AbsoluteValue = true;
			combined.Negative = read.Negative;
		}
		else if (read.Negative)
		{
			if (combined.IsImmediate)
			{
				// A negated immediate read keeps its modifier, so the value stays the same bits with the negation applied.
				if (combined.Negative)
				{
					return null;
				}
				combined.Negative = true;
			}
			else
			{
				combined.Negative = !combined.Negative;
			}
		}
		return combined;
	}
}
