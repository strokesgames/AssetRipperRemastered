using AssetRipper.ShaderDecompiler.Blobs;

namespace AssetRipper.ShaderDecompiler.Usil.Readability;

/// <summary>
/// Rewrites an <c>if</c> whose branches each only copy a value to the same register as a selection:
/// <c>if (c) { d = a; } else { d = b; }</c> becomes <c>d = c ? a : b;</c>.
/// </summary>
/// <remarks>
/// <para>
/// SPIR-V converters write a selection as such a branch. Both copies read registers or constants, which has no side effects,
/// so reading both and keeping one gives the same value. Branches that the original program kept as branches
/// (<see cref="UsilInstruction.IsBranch"/>) and conditional jumps stay as they are, because their attribute tells the
/// compiler to keep them.
/// </para>
/// <para>
/// The copies must write the same components of the same register and must both be plain copies or both float copies
/// (with a negation or absolute value), so the selection copies its values the same way.
/// </para>
/// </remarks>
internal sealed class UsilSelectIdiom : IUsilOptimizer
{
	/// <inheritdoc/>
	public bool Run(UShaderProgram shader, ShaderParameters shaderParameters)
	{
		List<UsilInstruction> instructions = shader.Instructions;
		List<UsilInstruction?> result = [.. instructions];
		bool changed = false;
		for (int i = 0; i + 4 < instructions.Count; i++)
		{
			UsilInstruction condition = instructions[i];
			if (condition.InstructionType is not (UsilInstructionType.IfTrue or UsilInstructionType.IfFalse) || condition.IsBranch || condition.IsConditionalJump
				|| condition.Commented || condition.SrcOperands.Count != 1
				|| instructions[i + 2].InstructionType != UsilInstructionType.Else || instructions[i + 4].InstructionType != UsilInstructionType.EndIf
				|| !IsCopy(instructions[i + 1]) || !IsCopy(instructions[i + 3]))
			{
				continue;
			}
			UsilInstruction whenTrue = instructions[condition.InstructionType == UsilInstructionType.IfTrue ? i + 1 : i + 3];
			UsilInstruction whenFalse = instructions[condition.InstructionType == UsilInstructionType.IfTrue ? i + 3 : i + 1];
			UsilOperand dest = whenTrue.DestOperand!;
			UsilOperand otherDest = whenFalse.DestOperand!;
			UsilOperand test = condition.SrcOperands[0];
			if (dest.OperandType != otherDest.OperandType || dest.RegisterIndex != otherDest.RegisterIndex || !dest.Mask.AsSpan().SequenceEqual(otherDest.Mask)
				|| dest.IntegerStorage != otherDest.IntegerStorage || dest.ValueKind != otherDest.ValueKind
				|| UsilInstructionKinds.IsFloatCopy(whenTrue) != UsilInstructionKinds.IsFloatCopy(whenFalse)
				|| test.Mask.Length != 1 || test.LaneStorage is not null || !UsilChains.IsMovableValue(test))
			{
				continue;
			}
			UsilOperand selector = new(test);
			selector.Mask = [.. Enumerable.Repeat(test.Mask[0], dest.Mask.Length)];
			UsilInstruction select = new();
			select.InstructionType = UsilInstructionType.MoveConditional;
			select.DestOperand = dest;
			select.SrcOperands = [selector, whenTrue.SrcOperands[0], whenFalse.SrcOperands[0]];
			for (int index = i; index <= i + 4; index++)
			{
				result[index] = null;
			}
			result[i] = select;
			changed = true;
			i += 4;
		}
		if (changed)
		{
			UsilChains.Compact(result, instructions);
		}
		return changed;
	}

	/// <summary>
	/// Whether an instruction copies a register, constant or immediate to a register, with modifiers at most.
	/// </summary>
	private static bool IsCopy(UsilInstruction instruction)
	{
		return instruction.InstructionType == UsilInstructionType.Move && !instruction.Saturate && !instruction.Commented && instruction.ElementLocal is null
			&& instruction.SrcOperands.Count == 1 && UsilChains.IsMovableValue(instruction.SrcOperands[0])
			&& instruction.DestOperand is { ArrayRelative: null, LaneStorage: null, Negative: false, AbsoluteValue: false } dest
			&& dest.OperandType is UsilOperandType.TempRegister or UsilOperandType.OutputRegister
			&& dest.Mask.Length > 0 && instruction.SrcOperands[0].GetValueCount() == dest.Mask.Length;
	}
}
