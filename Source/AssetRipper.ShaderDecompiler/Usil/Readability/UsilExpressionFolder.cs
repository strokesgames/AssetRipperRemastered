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
/// HLSL compilers see through local variables, so the inlined form compiles to the same instructions. To keep lines
/// readable, a value whose expression would be longer than <see cref="MaxExpressionLength"/> characters stays an
/// assignment, and no statement grows past <see cref="MaxStatementLength"/>; the lengths are estimated from the operands,
/// because the names are not known yet. The writer inlines every marked value or, when it cannot, none of them, see
/// <see cref="Hlsl.UShaderFunctionToHlsl"/>: the decision to move a value past a later write depends on the values
/// inlined into it.
/// </para>
/// </remarks>
internal sealed class UsilExpressionFolder : IUsilOptimizer
{
	/// <summary>
	/// The longest estimated expression that is inlined, in characters.
	/// </summary>
	private const int MaxExpressionLength = 90;

	/// <summary>
	/// The longest estimated statement that inlining may produce, in characters.
	/// </summary>
	private const int MaxStatementLength = 140;

	/// <inheritdoc/>
	public bool Run(UShaderProgram shader, ShaderParameters shaderParameters)
	{
		UsilDefUse? defUse = UsilDefUse.Analyze(shader.Instructions);
		if (defUse is null)
		{
			return false;
		}
		List<UsilInstruction> instructions = shader.Instructions;
		HashSet<int> refused = [];
		while (true)
		{
			Dictionary<int, int> readers = Fold(defUse, refused);
			// A value whose computation would move past a statement is refused, and the folding runs again, because the
			// values inlined into others decide which writes in between matter.
			List<int> moved = [.. readers.Where(pair => !IsAdjacent(readers, pair.Key, pair.Value)).Select(pair => pair.Key)];
			if (moved.Count == 0)
			{
				return readers.Count > 0;
			}
			refused.UnionWith(moved);
			foreach (UsilInstruction instruction in instructions)
			{
				instruction.IsInlined = false;
				foreach (UsilOperand source in instruction.SrcOperands)
				{
					source.InlinedDefinition = null;
				}
			}
		}
	}

	/// <summary>
	/// Whether every instruction between a value and its reader is inlined into the same statement, so the statement
	/// computes its values in the order the program did and nothing else runs in between.
	/// </summary>
	/// <remarks>
	/// The Direct3D compiler schedules and packs instructions in the order of the source, so moving a computation past
	/// other statements can change which instructions it pairs into one vector instruction.
	/// </remarks>
	private static bool IsAdjacent(Dictionary<int, int> readers, int definition, int reader)
	{
		int statement = GetStatement(readers, definition);
		for (int i = definition + 1; i < reader; i++)
		{
			if (GetStatement(readers, i) != statement)
			{
				return false;
			}
		}
		return true;
	}

	/// <summary>
	/// The statement an instruction's value is written in: the instruction itself, or the statement of its reader.
	/// </summary>
	private static int GetStatement(Dictionary<int, int> readers, int index)
	{
		while (readers.TryGetValue(index, out int reader))
		{
			index = reader;
		}
		return index;
	}

	/// <summary>
	/// Marks the values to inline, except those in <paramref name="refused"/>.
	/// </summary>
	/// <returns>The reader of each inlined value, by instruction index.</returns>
	private static Dictionary<int, int> Fold(UsilDefUse defUse, HashSet<int> refused)
	{
		List<UsilInstruction> instructions = defUse.Instructions;
		// The register reads each instruction's expression performs, with the reads of the values inlined into it.
		Dictionary<UsilInstruction, List<UsilOperand>> reads = new(ReferenceEqualityComparer.Instance);
		// The estimated length of each inlined instruction's expression.
		Dictionary<UsilInstruction, int> lengths = new(ReferenceEqualityComparer.Instance);
		Dictionary<int, int> readers = [];
		for (int i = 0; i < instructions.Count; i++)
		{
			UsilInstruction definition = instructions[i];
			if (refused.Contains(i) || defUse.IsInCompilerChosenBranch(i) || !UsilInlining.CanInlineDefinition(definition)
				|| !TryFindReader(defUse, i, out int reader, out UsilOperand? operand))
			{
				continue;
			}
			int length = EstimateLength(definition, lengths);
			List<UsilOperand> definitionReads = GetReads(definition, reads);
			if (length > MaxExpressionLength || !IsUnchangedUntil(instructions, definitionReads, i + 1, reader))
			{
				continue;
			}
			lengths[definition] = length;
			operand.InlinedDefinition = definition;
			if (EstimateLength(instructions[reader], lengths) > MaxStatementLength)
			{
				operand.InlinedDefinition = null;
				lengths.Remove(definition);
				continue;
			}
			definition.IsInlined = true;
			reads[definition] = definitionReads;
			readers.Add(i, reader);
		}
		return readers;
	}

	/// <summary>
	/// Estimates the length of an instruction's HLSL expression, with the expressions of the values inlined into it.
	/// </summary>
	private static int EstimateLength(UsilInstruction instruction, Dictionary<UsilInstruction, int> lengths)
	{
		int overhead = instruction.InstructionType switch
		{
			UsilInstructionType.Add or UsilInstructionType.Subtract or UsilInstructionType.Multiply or UsilInstructionType.Divide
				or UsilInstructionType.And or UsilInstructionType.Or or UsilInstructionType.Xor or UsilInstructionType.Remainder => 3,
			UsilInstructionType.ShiftLeft or UsilInstructionType.ShiftRight => 5,
			UsilInstructionType.MultiplyAdd => 6,
			UsilInstructionType.Move => 0,
			UsilInstructionType.MoveConditional => 14,
			UsilInstructionType.Equal or UsilInstructionType.NotEqual or UsilInstructionType.LessThan or UsilInstructionType.LessThanOrEqual
				or UsilInstructionType.GreaterThan or UsilInstructionType.GreaterThanOrEqual => 26,
			UsilInstructionType.Sample or UsilInstructionType.SampleLODBias or UsilInstructionType.SampleComparison
				or UsilInstructionType.SampleComparisonLODZero or UsilInstructionType.SampleLOD or UsilInstructionType.SampleDerivative
				or UsilInstructionType.Gather or UsilInstructionType.GatherComparison => 20,
			UsilInstructionType.Intrinsic => instruction.Intrinsic?.Template?.Length ?? (instruction.Intrinsic?.Name.Length ?? 8) + 4,
			_ => 10,
		};
		int length = overhead + (instruction.Saturate ? 10 : 0);
		foreach (UsilOperand source in instruction.SrcOperands)
		{
			length += EstimateOperandLength(source, lengths);
		}
		return length;
	}

	private static int EstimateOperandLength(UsilOperand operand, Dictionary<UsilInstruction, int> lengths)
	{
		if (operand.InlinedDefinition is { } inner && lengths.TryGetValue(inner, out int innerLength))
		{
			return innerLength + 2;
		}
		int modifiers = (operand.Negative ? 1 : 0) + (operand.AbsoluteValue ? 5 : 0);
		return modifiers + operand.OperandType switch
		{
			UsilOperandType.ImmediateFloat or UsilOperandType.ImmediateInt => operand.GetValueCount() == 1 ? 5 : 9 * operand.GetValueCount(),
			UsilOperandType.TempRegister => operand.IntegerStorage ? 18 : 10,
			UsilOperandType.InputRegister or UsilOperandType.OutputRegister => 8,
			UsilOperandType.ConstantBuffer => operand.ArrayRelative is null ? 22 : 40,
			UsilOperandType.Matrix => operand.MetadataName?.Length ?? 22,
			UsilOperandType.ResourceRegister or UsilOperandType.SamplerRegister => 18,
			UsilOperandType.Multiple => 12 * Math.Max(operand.Children.Length, 1),
			UsilOperandType.Comment => 0,
			_ => 12,
		};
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
		return UsilInlining.CanReadInline(readerInstruction, sourceIndex) && !GivesConstantsToFold(definition, readerInstruction, sourceIndex)
			&& !IsRegroupedCondition(definition, readerInstruction);
	}

	/// <summary>
	/// Whether inlining would give the compiler a condition it compiles differently from the original: a value in a loop
	/// exit, where it moves the operands' loads out of the loop, a value tested for zero, whose negated comparison it
	/// inverts, or a comparison or bit operation inside a chain of bit operations, which it regroups and packs into vector
	/// comparisons.
	/// </summary>
	/// <remarks>
	/// Both forms compute the same bits; they are kept as assignments so the program compiles to the original instructions.
	/// </remarks>
	private static bool IsRegroupedCondition(UsilInstruction definition, UsilInstruction reader)
	{
		if (reader.InstructionType is UsilInstructionType.IfTrue or UsilInstructionType.IfFalse && reader.IsConditionalJump)
		{
			return true;
		}
		if (reader.InstructionType == UsilInstructionType.IfFalse)
		{
			// if (!(a >= b)) is compiled as a < b, which differs for NaN, where the original tested the mask for zero.
			return true;
		}
		// A comparison ANDed with a constant is a selection of the constant, not a chain.
		return reader.InstructionType is UsilInstructionType.And or UsilInstructionType.Or or UsilInstructionType.Xor
			&& !reader.SrcOperands.Any(operand => operand.IsImmediate)
			&& (definition.IsComparisonType() || definition.InstructionType is UsilInstructionType.And or UsilInstructionType.Or or UsilInstructionType.Xor);
	}

	/// <summary>
	/// Whether inlining would put a constant of <paramref name="definition"/> into an operation of the same kind in its
	/// reader, such as <c>(a + 1.0) + b</c> or <c>(a * 0.5) * b</c>, or a division into a product.
	/// </summary>
	/// <remarks>
	/// The Direct3D compiler reorders such expressions to fold their constants (<c>(a + b) + 1.0</c>), turns
	/// <c>a * (1.0 / b)</c> into <c>a / b</c>, which rounds differently, and drops the lanes of an arithmetic operation with
	/// a constant 0 or 1 in them. It does not when the values are separate assignments, as in the original program, so
	/// these values stay assignments.
	/// </remarks>
	private static bool GivesConstantsToFold(UsilInstruction definition, UsilInstruction reader, int index)
	{
		OperationKind context = reader.InstructionType switch
		{
			UsilInstructionType.Add or UsilInstructionType.Subtract => OperationKind.Additive,
			UsilInstructionType.Multiply or UsilInstructionType.Divide => OperationKind.Multiplicative,
			UsilInstructionType.MultiplyAdd => index == 2 ? OperationKind.Additive : OperationKind.Multiplicative,
			UsilInstructionType.And or UsilInstructionType.Or or UsilInstructionType.Xor => OperationKind.Bitwise,
			UsilInstructionType.Minimum => OperationKind.Minimum,
			UsilInstructionType.Maximum => OperationKind.Maximum,
			_ => OperationKind.Other,
		};
		if (context == OperationKind.Other)
		{
			return false;
		}
		if (definition.InstructionType == UsilInstructionType.Divide && context == OperationKind.Multiplicative)
		{
			return true;
		}
		if (definition.SrcOperands.Any(HasIdentityLane) && definition.InstructionType is UsilInstructionType.Add or UsilInstructionType.Subtract
			or UsilInstructionType.Multiply or UsilInstructionType.Divide or UsilInstructionType.MultiplyAdd)
		{
			// A constant vector with lanes of 0 or 1 lets the compiler drop those lanes' operations in the enclosing expression.
			return true;
		}
		bool hasConstant = definition.SrcOperands.Any(operand => operand.IsImmediate);
		OperationKind kind = definition.InstructionType switch
		{
			UsilInstructionType.Add or UsilInstructionType.Subtract or UsilInstructionType.MultiplyAdd => OperationKind.Additive,
			UsilInstructionType.Multiply or UsilInstructionType.Divide => OperationKind.Multiplicative,
			UsilInstructionType.And or UsilInstructionType.Or or UsilInstructionType.Xor => OperationKind.Bitwise,
			UsilInstructionType.Minimum => OperationKind.Minimum,
			UsilInstructionType.Maximum => OperationKind.Maximum,
			_ => OperationKind.Other,
		};
		return hasConstant && kind == context;
	}

	/// <summary>
	/// Whether an immediate vector has a lane of 0, 1 or -1 next to other values, such as <c>float3(1.0, 0.0, 0.0)</c>:
	/// inside an expression the compiler simplifies those lanes away (<c>a * 0</c>, <c>a * 1</c>, <c>a + 0</c>) and
	/// packs the rest differently.
	/// </summary>
	private static bool HasIdentityLane(UsilOperand operand)
	{
		return operand.OperandType switch
		{
			UsilOperandType.ImmediateFloat => operand.ImmFloat.Distinct().Count() > 1 && operand.ImmFloat.Any(value => value is 0f or 1f or -1f),
			UsilOperandType.ImmediateInt => operand.ImmInt.Distinct().Count() > 1 && operand.ImmInt.Any(value => value is 0 or 1 or -1),
			_ => false,
		};
	}

	/// <summary>
	/// The kinds of operations the compiler reassociates.
	/// </summary>
	private enum OperationKind
	{
		Other,
		Additive,
		Multiplicative,
		Bitwise,
		Minimum,
		Maximum,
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
