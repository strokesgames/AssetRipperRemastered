using AssetRipper.ShaderDecompiler.Dxil.ControlFlow;
using AssetRipper.ShaderDecompiler.Dxil.Llvm;
using AssetRipper.ShaderDecompiler.Usil;

namespace AssetRipper.ShaderDecompiler.Dxil;

/// <summary>
/// Register component placement: values that are used together as a vector share a register, and adjacent scalar moves
/// are merged into vector moves.
/// </summary>
/// <remarks>
/// DXIL has no vectors, so a dot product or a texture coordinate is a list of scalars. When those scalars are computed
/// into consecutive components of one register, the vector operand reads them in place (<c>dot(tmp3.xyz, ...)</c>)
/// instead of copying them together first, which reads better and gives FXC the vector shape of the original source.
/// </remarks>
internal sealed partial class DxilToUsil
{
	private readonly Dictionary<LlvmValue, UsilOperand> laneHints = [];

	/// <summary>
	/// The register components reserved for the constants of a hinted vector.
	/// </summary>
	private readonly HashSet<(int Register, int Component)> constantLanes = [];

	/// <summary>
	/// Reserves a register for each group of values that an operation reads as one vector.
	/// </summary>
	private void ComputeLaneHints(DxilControlFlowGraph graph)
	{
		foreach (LlvmBasicBlock block in graph.Blocks)
		{
			Dictionary<(long Id, long Row), LlvmValue?[]> outputs = [];
			Dictionary<(long Opcode, long Id, long Row, LlvmValue? First, LlvmValue? Second), List<(long Column, LlvmValue Value)>> evaluations = [];
			foreach (LlvmInstruction instruction in block.Instructions)
			{
				if (instruction.Opcode != LlvmOpcode.Call || instruction.Callee is not { } callee || !callee.Name.StartsWith(OperationPrefix, StringComparison.Ordinal))
				{
					continue;
				}
				ReadOnlySpan<LlvmValue> arguments = instruction.Arguments;
				if (arguments.Length == 0 || !TryGetInteger(arguments[0], out long number))
				{
					continue;
				}
				switch ((DxilOpCode)number)
				{
					case DxilOpCode.Dot2:
						Hint(arguments.Slice(1, 2));
						Hint(arguments.Slice(3, 2));
						break;
					case DxilOpCode.Dot3:
						Hint(arguments.Slice(1, 3));
						Hint(arguments.Slice(4, 3));
						break;
					case DxilOpCode.Dot4:
						Hint(arguments.Slice(1, 4));
						Hint(arguments.Slice(5, 4));
						break;
					case DxilOpCode.Sample:
					case DxilOpCode.SampleBias:
					case DxilOpCode.SampleLevel:
					case DxilOpCode.SampleCmp:
					case DxilOpCode.SampleCmpLevelZero:
					case DxilOpCode.TextureGather:
					case DxilOpCode.TextureGatherCmp:
						Hint(arguments.Slice(3, GetCoordinateCount(GetResourceKind(arguments[1]))));
						break;
					case DxilOpCode.SampleGrad:
						{
							DxilResourceKind kind = GetResourceKind(arguments[1]);
							Hint(arguments.Slice(3, GetCoordinateCount(kind)));
							Hint(arguments.Slice(10, GetOffsetCount(kind)));
							Hint(arguments.Slice(13, GetOffsetCount(kind)));
						}
						break;
					case DxilOpCode.EvalSnapped or DxilOpCode.EvalSampleIndex or DxilOpCode.EvalCentroid when arguments.Length > 3
						&& TryGetInteger(arguments[1], out long evaluatedId) && TryGetInteger(arguments[2], out long evaluatedRow) && TryGetInteger(arguments[3], out long evaluatedColumn):
						{
							// The components of one attribute evaluated with the same arguments become one vector evaluation.
							(long, long, long, LlvmValue?, LlvmValue?) key = (number, evaluatedId, evaluatedRow, arguments.Length > 4 ? arguments[4] : null, arguments.Length > 5 ? arguments[5] : null);
							if (!evaluations.TryGetValue(key, out List<(long Column, LlvmValue Value)>? group))
							{
								group = [];
								evaluations.Add(key, group);
							}
							group.Add((evaluatedColumn, instruction));
						}
						break;
					case DxilOpCode.StoreOutput when arguments.Length > 4 && TryGetInteger(arguments[1], out long id) && TryGetInteger(arguments[2], out long row)
						&& TryGetInteger(arguments[3], out long column) && column is >= 0 and < 4:
						{
							if (!outputs.TryGetValue((id, row), out LlvmValue?[]? lanes))
							{
								lanes = new LlvmValue?[4];
								outputs.Add((id, row), lanes);
							}
							lanes[column] = arguments[4];
						}
						break;
				}
			}
			foreach (LlvmValue?[] lanes in outputs.Values)
			{
				HintOutput(lanes);
			}
			foreach (List<(long Column, LlvmValue Value)> group in evaluations.Values)
			{
				HintEvaluation(group);
			}
		}
	}

	private DxilResourceKind GetResourceKind(LlvmValue handle)
	{
		// The handle is created by createHandle(class, range id, ...), possibly wrapped by annotateHandle. Only malformed data
		// wraps a handle more than once, possibly in itself, so the wrappers are followed a bounded number of times.
		LlvmValue current = handle;
		for (int depth = 0; depth <= MaxNestingDepth; depth++)
		{
			if (current is not LlvmInstruction { Opcode: LlvmOpcode.Call } call || call.Arguments.Length < 3 || !TryGetInteger(call.Arguments[0], out long number))
			{
				break;
			}
			ReadOnlySpan<LlvmValue> arguments = call.Arguments;
			switch ((DxilOpCode)number)
			{
				case DxilOpCode.AnnotateHandle:
					current = arguments[1];
					continue;
				case DxilOpCode.CreateHandle when TryGetInteger(arguments[1], out long resourceClass) && TryGetInteger(arguments[2], out long rangeId):
					return info.FindResource((DxilResourceClass)resourceClass, rangeId)?.Kind ?? DxilResourceKind.Texture2D;
				case DxilOpCode.CreateHandleFromBinding when FindBoundResource(arguments[1]) is { } bound:
					return bound.Kind;
			}
			break;
		}
		return DxilResourceKind.Texture2D;
	}

	private void Hint(ReadOnlySpan<LlvmValue> values)
	{
		if (values.Length < 2 || values.Length > 4)
		{
			return;
		}
		// Computed values take their position; constants are written into the free positions when the vector is read.
		HashSet<LlvmValue> distinct = [];
		int computed = 0;
		foreach (LlvmValue value in values)
		{
			if (value is LlvmConstant)
			{
				continue;
			}
			if (!distinct.Add(value) || !DefinesLane(value) || laneHints.ContainsKey(value))
			{
				return;
			}
			computed++;
		}
		if (computed == 0 || (computed == 1 && values.Length == 2))
		{
			return;
		}
		int register = AllocateRegister();
		for (int i = 0; i < values.Length; i++)
		{
			if (values[i] is LlvmConstant)
			{
				constantLanes.Add((register, i));
			}
			else
			{
				laneHints.Add(values[i], Temp(register, [i]));
			}
		}
	}


	private void HintOutput(LlvmValue?[] lanes)
	{
		HashSet<LlvmValue> distinct = [];
		int count = 0;
		foreach (LlvmValue? value in lanes)
		{
			if (value is null)
			{
				continue;
			}
			if (!distinct.Add(value) || !DefinesLane(value) || laneHints.ContainsKey(value))
			{
				return;
			}
			count++;
		}
		if (count < 2)
		{
			return;
		}
		int register = AllocateRegister();
		for (int i = 0; i < lanes.Length; i++)
		{
			if (lanes[i] is { } value)
			{
				laneHints.Add(value, Temp(register, [i]));
			}
		}
	}

	/// <summary>
	/// Reserves one register for the components of an attribute that are evaluated with the same arguments, in the order of
	/// their columns, so that <see cref="MergeAttributeEvaluations"/> can join them.
	/// </summary>
	private void HintEvaluation(List<(long Column, LlvmValue Value)> group)
	{
		if (group.Count is < 2 or > 4 || group.Select(g => g.Column).Distinct().Count() != group.Count || group.Any(g => laneHints.ContainsKey(g.Value)))
		{
			return;
		}
		int register = AllocateRegister();
		List<(long Column, LlvmValue Value)> ordered = group.OrderBy(g => g.Column).ToList();
		for (int i = 0; i < ordered.Count; i++)
		{
			laneHints.Add(ordered[i].Value, Temp(register, [i]));
		}
	}

	/// <summary>
	/// Joins adjacent evaluations of components of one input attribute with the same arguments into one vector evaluation,
	/// as FXC writes <c>EvaluateAttributeCentroid(input.uv)</c>.
	/// </summary>
	internal static void MergeAttributeEvaluations(List<UsilInstruction> instructions)
	{
		for (int index = 0; index < instructions.Count; index++)
		{
			UsilInstruction first = instructions[index];
			if (!IsAttributeEvaluation(first))
			{
				continue;
			}
			int next = index + 1;
			while (next < instructions.Count && CanJoinEvaluation(first, instructions[next]))
			{
				UsilInstruction joined = instructions[next];
				first.DestOperand!.Mask = [.. first.DestOperand.Mask, joined.DestOperand!.Mask[0]];
				first.SrcOperands[0].Mask = [.. first.SrcOperands[0].Mask, joined.SrcOperands[0].Mask[0]];
				instructions.RemoveAt(next);
			}
		}
	}

	private static bool IsAttributeEvaluation(UsilInstruction instruction)
	{
		return instruction.InstructionType == UsilInstructionType.Intrinsic && instruction.Intrinsic is { ReadsInputAttribute: true }
			&& instruction.DestOperand is { OperandType: UsilOperandType.TempRegister, Mask.Length: > 0 }
			&& instruction.SrcOperands.Count > 0 && instruction.SrcOperands[0].OperandType == UsilOperandType.InputRegister;
	}

	private static bool CanJoinEvaluation(UsilInstruction group, UsilInstruction candidate)
	{
		if (!IsAttributeEvaluation(candidate) || candidate.DestOperand!.Mask.Length != 1 || candidate.SrcOperands[0].Mask.Length != 1
			|| !string.Equals(group.Intrinsic!.Name, candidate.Intrinsic!.Name, StringComparison.Ordinal) || group.SrcOperands.Count != candidate.SrcOperands.Count)
		{
			return false;
		}
		UsilOperand destination = group.DestOperand!;
		UsilOperand attribute = group.SrcOperands[0];
		// The next destination and attribute components must follow the last ones, so that both stay in order.
		if (candidate.DestOperand.RegisterIndex != destination.RegisterIndex || candidate.DestOperand.Mask[0] != destination.Mask[^1] + 1
			|| candidate.SrcOperands[0].RegisterIndex != attribute.RegisterIndex || candidate.SrcOperands[0].Mask[0] != attribute.Mask[^1] + 1)
		{
			return false;
		}
		for (int i = 1; i < group.SrcOperands.Count; i++)
		{
			if (!string.Equals(group.SrcOperands[i].ToString(), candidate.SrcOperands[i].ToString(), StringComparison.Ordinal))
			{
				return false;
			}
		}
		return true;
	}

	/// <summary>
	/// Whether the conversion of <paramref name="value"/> computes it into a new register component, so that the component
	/// can be chosen in advance.
	/// </summary>
	private static bool DefinesLane(LlvmValue value)
	{
		if (value is not LlvmInstruction instruction || !(instruction.Type.IsFloatingPoint || instruction.Type.IsInteger))
		{
			return false;
		}
		switch (instruction.Opcode)
		{
			case LlvmOpcode.Binary:
			case LlvmOpcode.Cast:
			case LlvmOpcode.Compare:
			case LlvmOpcode.Select:
			case LlvmOpcode.Load:
				return true;
			case LlvmOpcode.Call:
				if (instruction.Arguments.Length == 0 || !TryGetInteger(instruction.Arguments[0], out long number))
				{
					return false;
				}
				return (DxilOpCode)number is DxilOpCode.FAbs or DxilOpCode.Saturate or DxilOpCode.Cos or DxilOpCode.Sin or DxilOpCode.Tan
					or DxilOpCode.Acos or DxilOpCode.Asin or DxilOpCode.Atan or DxilOpCode.Hcos or DxilOpCode.Hsin or DxilOpCode.Htan or DxilOpCode.Exp
					or DxilOpCode.Frc or DxilOpCode.Log or DxilOpCode.Sqrt or DxilOpCode.Rsqrt or DxilOpCode.RoundNearestEven
					or DxilOpCode.RoundNegativeInfinity or DxilOpCode.RoundPositiveInfinity or DxilOpCode.RoundZero
					or DxilOpCode.FMax or DxilOpCode.FMin or DxilOpCode.IMax or DxilOpCode.IMin or DxilOpCode.UMax or DxilOpCode.UMin
					or DxilOpCode.FMad or DxilOpCode.IMad or DxilOpCode.UMad or DxilOpCode.Dot2 or DxilOpCode.Dot3 or DxilOpCode.Dot4
					or DxilOpCode.DerivCoarseX or DxilOpCode.DerivCoarseY or DxilOpCode.DerivFineX or DxilOpCode.DerivFineY;
			default:
				return false;
		}
	}

	/// <summary>
	/// Merges runs of adjacent single-component moves into one register from one source row into a vector move.
	/// </summary>
	internal static void MergeMoves(List<UsilInstruction> instructions)
	{
		List<UsilInstruction> result = new(instructions.Count);
		int index = 0;
		while (index < instructions.Count)
		{
			UsilInstruction first = instructions[index];
			if (!IsMergeableMove(first))
			{
				result.Add(first);
				index++;
				continue;
			}
			List<UsilInstruction> group = [first];
			int next = index + 1;
			while (next < instructions.Count && CanJoin(group, instructions[next]))
			{
				group.Add(instructions[next]);
				next++;
			}
			result.Add(group.Count == 1 ? first : Merge(group));
			index = next;
		}
		instructions.Clear();
		instructions.AddRange(result);
	}

	private static bool IsMergeableMove(UsilInstruction instruction)
	{
		if (instruction.InstructionType != UsilInstructionType.Move || instruction.Saturate || instruction.Commented || instruction.SrcOperands.Count != 1)
		{
			return false;
		}
		UsilOperand? destination = instruction.DestOperand;
		UsilOperand source = instruction.SrcOperands[0];
		if (destination is not { OperandType: UsilOperandType.TempRegister or UsilOperandType.OutputRegister, ArrayRelative: null } || destination.Mask.Length != 1)
		{
			return false;
		}
		if (source.Negative || source.AbsoluteValue)
		{
			return false;
		}
		if (source.IsImmediate)
		{
			return source.GetValueCount() == 1;
		}
		// Vertices, control points and patch constants are read-only rows like inputs; their index may be a system value.
		if (source.OperandType is UsilOperandType.InputControlPointRegister or UsilOperandType.OutputControlPointRegister or UsilOperandType.PatchConstantRegister)
		{
			return source.Mask.Length == 1 && (source.ArrayRelative is null || IsSystemValueIndex(source.ArrayRelative));
		}
		return source.OperandType is UsilOperandType.TempRegister or UsilOperandType.InputRegister or UsilOperandType.ConstantBuffer
			&& source.ArrayRelative is null && source.Mask.Length == 1;
	}

	/// <summary>
	/// Whether an index is a system value that no instruction writes, such as the output control point ID, so that two
	/// reads with it read the same row.
	/// </summary>
	private static bool IsSystemValueIndex(UsilOperand index)
	{
		return index.OperandType is UsilOperandType.OutputControlPointID or UsilOperandType.InputGSInstanceID or UsilOperandType.InputPrimitiveID
			&& index.ArrayRelative is null && !index.Negative && !index.AbsoluteValue;
	}

	/// <summary>
	/// Whether two relative indices are the same value: both absent, or the same system value component.
	/// </summary>
	private static bool SameRelativeIndex(UsilOperand? a, UsilOperand? b)
	{
		if (a is null || b is null)
		{
			return a is null && b is null;
		}
		return a.OperandType == b.OperandType && a.Mask.SequenceEqual(b.Mask);
	}

	private static bool CanJoin(List<UsilInstruction> group, UsilInstruction candidate)
	{
		if (!IsMergeableMove(candidate))
		{
			return false;
		}
		UsilOperand firstDestination = group[0].DestOperand!;
		UsilOperand firstSource = group[0].SrcOperands[0];
		UsilOperand destination = candidate.DestOperand!;
		UsilOperand source = candidate.SrcOperands[0];
		if (destination.OperandType != firstDestination.OperandType || destination.RegisterIndex != firstDestination.RegisterIndex)
		{
			return false;
		}
		if (group.Any(m => m.DestOperand!.Mask[0] == destination.Mask[0]))
		{
			return false;
		}
		if (source.IsImmediate || firstSource.IsImmediate)
		{
			return source.OperandType == firstSource.OperandType;
		}
		if (source.OperandType != firstSource.OperandType || source.RegisterIndex != firstSource.RegisterIndex || source.ArrayIndex != firstSource.ArrayIndex
			|| !SameRelativeIndex(source.ArrayRelative, firstSource.ArrayRelative))
		{
			return false;
		}
		// Merged moves read everything before writing: a read of a component an earlier move of the run writes must stay separate.
		return !(source.OperandType == destination.OperandType && source.RegisterIndex == destination.RegisterIndex
			&& group.Any(m => m.DestOperand!.Mask[0] == source.Mask[0]));
	}

	private static UsilInstruction Merge(List<UsilInstruction> group)
	{
		List<UsilInstruction> ordered = group.OrderBy(m => m.DestOperand!.Mask[0]).ToList();
		UsilOperand destination = new(ordered[0].DestOperand!);
		destination.Mask = ordered.Select(m => m.DestOperand!.Mask[0]).ToArray();
		UsilOperand firstSource = ordered[0].SrcOperands[0];
		UsilOperand source = new(firstSource);
		switch (firstSource.OperandType)
		{
			case UsilOperandType.ImmediateFloat:
				source.ImmFloat = ordered.Select(m => m.SrcOperands[0].ImmFloat[0]).ToArray();
				source.Mask = Enumerable.Range(0, ordered.Count).ToArray();
				break;
			case UsilOperandType.ImmediateInt:
				source.ImmInt = ordered.Select(m => m.SrcOperands[0].ImmInt[0]).ToArray();
				source.Mask = Enumerable.Range(0, ordered.Count).ToArray();
				break;
			default:
				source.Mask = ordered.Select(m => m.SrcOperands[0].Mask[0]).ToArray();
				break;
		}
		UsilInstruction merged = new();
		merged.InstructionType = UsilInstructionType.Move;
		merged.DestOperand = destination;
		merged.SrcOperands.Add(source);
		return merged;
	}
}
