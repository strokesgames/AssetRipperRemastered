using AssetRipper.ShaderDecompiler.Blobs;

namespace AssetRipper.ShaderDecompiler.Usil.Readability;

/// <summary>
/// Marks the temporary values that are read exactly once, so the HLSL writer writes each as an expression inside the
/// operand that reads it instead of as an assignment to a register: one nested expression per statement instead of one
/// instruction per line.
/// </summary>
/// <remarks>
/// <para>
/// A value is inlined only when moving its computation to the read cannot change what it computes:
/// </para>
/// <list type="bullet">
/// <item>its instruction has no side effects and reads no memory that can change (see <see cref="UsilInlining"/>);</item>
/// <item>every component of it that is read at all is read by one operand of one later instruction of the same block, and
/// that operand reads nothing else;</item>
/// <item>no instruction between the two writes a register the value reads, including the registers read by values
/// already inlined into it;</item>
/// <item>the reading instruction's writer reads that operand once, in one expression, so the value is computed once,
/// at the place where the original program read it from the register.</item>
/// </list>
/// <para>
/// HLSL compilers see through local variables, so the inlined form compiles to the same instructions. The writer keeps
/// the original assignment when the expression would be too long or cannot be written inline, see
/// <see cref="Hlsl.UShaderFunctionToHlsl"/>.
/// </para>
/// </remarks>
internal sealed class UsilExpressionFolder : IUsilOptimizer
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
		// The register reads each instruction's expression performs, with the reads of the values inlined into it.
		Dictionary<UsilInstruction, List<UsilOperand>> reads = new(ReferenceEqualityComparer.Instance);
		bool changed = false;
		for (int i = 0; i < instructions.Count; i++)
		{
			UsilInstruction definition = instructions[i];
			if (!UsilInlining.CanInlineDefinition(definition) || !TryFindReader(defUse, i, out int reader, out UsilOperand? operand))
			{
				continue;
			}
			List<UsilOperand> definitionReads = GetReads(definition, reads);
			if (!IsUnchangedUntil(instructions, definitionReads, i + 1, reader))
			{
				continue;
			}
			definition.IsInlined = true;
			operand.InlinedDefinition = definition;
			reads[definition] = definitionReads;
			changed = true;
		}
		return changed;
	}

	/// <summary>
	/// Finds the one operand that reads the value of instruction <paramref name="index"/>.
	/// </summary>
	private static bool TryFindReader(UsilDefUse defUse, int index, out int reader, [NotNullWhen(true)] out UsilOperand? operand)
	{
		reader = -1;
		operand = null;
		UsilInstruction definition = defUse.Instructions[index];
		UsilOperand dest = definition.DestOperand!;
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
			|| operand.InlinedDefinition is not null)
		{
			return false;
		}
		// Every lane of the operand reads this value and nothing else.
		for (int lane = 0; lane < operand.Mask.Length; lane++)
		{
			int component = operand.Mask[lane];
			if (!dest.Mask.Contains(component) || !defUse.IsOnlyDefinition(operand, lane, index, component))
			{
				return false;
			}
		}
		UsilInstruction readerInstruction = defUse.Instructions[reader];
		UsilOperand read = operand;
		int sourceIndex = readerInstruction.SrcOperands.FindIndex(source => ReferenceEquals(source, read));
		return UsilInlining.CanReadInline(readerInstruction, sourceIndex);
	}

	/// <summary>
	/// The register reads of an instruction's expression: its sources, with an inlined source replaced by the reads of
	/// its own expression.
	/// </summary>
	private static List<UsilOperand> GetReads(UsilInstruction instruction, Dictionary<UsilInstruction, List<UsilOperand>> reads)
	{
		List<UsilOperand> result = [];
		foreach (UsilOperand source in instruction.SrcOperands)
		{
			if (source.InlinedDefinition is { } inner && reads.TryGetValue(inner, out List<UsilOperand>? innerReads))
			{
				result.AddRange(innerReads);
			}
			else
			{
				result.Add(source);
			}
		}
		return result;
	}

	/// <summary>
	/// Whether no instruction from <paramref name="start"/> to before <paramref name="end"/> writes a register that one of
	/// <paramref name="reads"/> reads.
	/// </summary>
	private static bool IsUnchangedUntil(List<UsilInstruction> instructions, List<UsilOperand> reads, int start, int end)
	{
		for (int i = start; i < end; i++)
		{
			if (instructions[i].DestOperand is not { } dest)
			{
				continue;
			}
			foreach (UsilOperand read in reads)
			{
				if (UsilChains.Overlaps(dest, read))
				{
					return false;
				}
			}
		}
		return true;
	}
}
