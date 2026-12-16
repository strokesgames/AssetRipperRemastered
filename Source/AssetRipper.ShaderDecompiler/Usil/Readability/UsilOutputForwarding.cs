using AssetRipper.ShaderDecompiler.Blobs;

namespace AssetRipper.ShaderDecompiler.Usil.Readability;

/// <summary>
/// Writes the values a copy to an output register takes from temporaries directly to the output:
/// <c>tmp1.x = a; tmp1.y = b; out0.xy = tmp1.xy;</c> becomes <c>out0.x = a; out0.y = b;</c>.
/// </summary>
/// <remarks>
/// <para>
/// Converters from SSA programs (DXIL, SPIR-V) compute an output's components in temporaries and copy them to the output
/// register at the end. The instructions that compute the components write the output instead when:
/// </para>
/// <list type="bullet">
/// <item>the copy has no modifiers and each component it reads is defined by exactly one instruction of the same block,
/// which nothing else reads;</item>
/// <item>every component such an instruction writes is read by the copy, so the output gets no other components;</item>
/// <item>a call with several results, whose components are selected by the destination's letters, keeps its letters;</item>
/// <item>no instruction between the first of them and the copy reads the output register or writes the copied output
/// components, so the output ends with the same values.</item>
/// </list>
/// </remarks>
internal sealed class UsilOutputForwarding : IUsilOptimizer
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
		HashSet<int> retargeted = [];
		bool changed = false;
		for (int i = 0; i < instructions.Count; i++)
		{
			if (defUse.IsInCompilerChosenBranch(i) || TryForward(defUse, i, retargeted) is not { } definitions)
			{
				continue;
			}
			UsilInstruction copy = instructions[i];
			UsilOperand source = copy.SrcOperands[0];
			UsilOperand output = copy.DestOperand!;
			foreach (int definition in definitions)
			{
				UsilOperand dest = instructions[definition].DestOperand!;
				UsilOperand forwarded = new(output);
				forwarded.Mask = [.. dest.Mask.Select(component => output.Mask[Array.IndexOf(source.Mask, component)])];
				instructions[definition].DestOperand = forwarded;
				retargeted.Add(definition);
			}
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
	/// The instructions whose results the copy at <paramref name="index"/> moves to an output, when they can write the
	/// output themselves.
	/// </summary>
	private static List<int>? TryForward(UsilDefUse defUse, int index, HashSet<int> retargeted)
	{
		List<UsilInstruction> instructions = defUse.Instructions;
		UsilInstruction copy = instructions[index];
		if (copy.InstructionType != UsilInstructionType.Move || copy.Saturate || copy.Commented || copy.ElementLocal is not null || copy.SrcOperands.Count != 1
			|| copy.DestOperand is not { OperandType: UsilOperandType.OutputRegister, ArrayRelative: null, LaneStorage: null, Negative: false, AbsoluteValue: false } output
			|| copy.SrcOperands[0] is not { } source || !UsilChains.IsPlainRegisterRead(source, UsilOperandType.TempRegister)
			|| source.Mask.Length != output.Mask.Length || source.Mask.Distinct().Count() != source.Mask.Length
			|| output.Mask.Distinct().Count() != output.Mask.Length)
		{
			return null;
		}
		List<int> definitions = [];
		for (int lane = 0; lane < source.Mask.Length; lane++)
		{
			if (defUse.GetReachingDefinitions(source, lane) is not { Count: 1 } reaching)
			{
				return null;
			}
			int definition = reaching.First() / 4;
			if (!definitions.Contains(definition))
			{
				definitions.Add(definition);
			}
		}
		int first = definitions.Min();
		if (!defUse.InSameBlock(first, index))
		{
			return null;
		}
		foreach (int definition in definitions)
		{
			UsilInstruction instruction = instructions[definition];
			if (retargeted.Contains(definition) || instruction.Commented || instruction.ElementLocal is not null || instruction.IsInlined
				|| instruction.DestOperand is not { OperandType: UsilOperandType.TempRegister, ArrayRelative: null, LaneStorage: null } dest
				|| dest.Mask.Distinct().Count() != dest.Mask.Length)
			{
				return null;
			}
			// Every component the instruction writes is copied, and the copy is its only reader.
			foreach (int component in dest.Mask)
			{
				if (!source.Mask.Contains(component) || defUse.GetUses(definition, component).Any(use => !ReferenceEquals(use.Operand, source)))
				{
					return null;
				}
			}
			// A call with several results gives each destination component the result its letter names, so other letters
			// would select other results.
			if (instruction.InstructionType == UsilInstructionType.Intrinsic && instruction.Intrinsic is { ResultComponents: > 1 }
				&& dest.Mask.Any(component => output.Mask[Array.IndexOf(source.Mask, component)] != component))
			{
				return null;
			}
		}
		// Nothing between the first definition and the copy may read the output or write the copied components.
		for (int i = first; i < index; i++)
		{
			UsilInstruction instruction = instructions[i];
			if (instruction.DestOperand is { OperandType: UsilOperandType.OutputRegister } written && written.RegisterIndex == output.RegisterIndex
				&& written.Mask.Any(output.Mask.Contains))
			{
				return null;
			}
			if (instruction.SrcOperands.Any(operand => ReadsOutput(operand, output.RegisterIndex)))
			{
				return null;
			}
		}
		return definitions;
	}

	private static bool ReadsOutput(UsilOperand operand, int register)
	{
		return (operand.OperandType == UsilOperandType.OutputRegister && operand.RegisterIndex == register)
			|| (operand.ArrayRelative is { } relative && ReadsOutput(relative, register))
			|| operand.Children.Any(child => ReadsOutput(child, register));
	}
}
