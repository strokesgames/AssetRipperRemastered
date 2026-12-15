using AssetRipper.ShaderDecompiler.Usil;

namespace AssetRipper.ShaderDecompiler.Vulkan;

internal sealed partial class SpirvToUsil
{
	/// <summary>
	/// Finds values that are computed only to be stored to a variable right away, so that they can be computed in the
	/// variable's register instead of a temporary of their own.
	/// </summary>
	/// <remarks>
	/// glslang writes every assignment of HLSLcc's output as a computation followed by a store. The value qualifies when the
	/// store is its only use, nothing but access chains lies between the two, the store has a constant access chain, and the
	/// instruction that computes it writes its destination once, after reading every source. The pattern
	/// <c>v = shuffle(v, x)</c> that keeps some components of <c>v</c> where they are qualifies too: only the components from
	/// <c>x</c> are written.
	/// </remarks>
	private void FindCoalescedStores(SpirvFunction function, Dictionary<uint, List<(uint Block, int Index)>> uses)
	{
		foreach (SpirvBlock block in function.Blocks)
		{
			Dictionary<uint, int> definitions = [];
			for (int j = 0; j < block.Instructions.Count; j++)
			{
				SpirvInstruction store = block.Instructions[j];
				if (SpirvOpInfo.HasResult(store.Op) && SpirvOpInfo.HasResultType(store.Op))
				{
					definitions[store[1]] = j;
				}
				if (store.Op != SpirvOp.Store || !definitions.TryGetValue(store[1], out int i))
				{
					continue;
				}
				uint value = store[1];
				uint root = GetRoot(store[0]);
				if (!IsAliasableRoot(root) || TryGetStaticPathIndices(store[0]) is null
					|| !uses.TryGetValue(value, out List<(uint Block, int Index)>? valueUses) || valueUses.Count != 1 || valueUses[0] != (block.Label, j))
				{
					continue;
				}
				bool onlyChains = true;
				for (int k = i + 1; k < j; k++)
				{
					SpirvInstruction between = block.Instructions[k];
					onlyChains &= between.Op is SpirvOp.AccessChain or SpirvOp.InBoundsAccessChain && TryGetStaticPathIndices(between[1]) is not null;
				}
				SpirvInstruction definition = block.Instructions[i];
				if (onlyChains && (WritesDestinationOnce(definition) || IsPartialStoreShuffle(definition, root)) && !IsStaticPositionFlip(store))
				{
					coalescedStores[value] = store[0];
				}
			}
		}
	}

	/// <summary>
	/// Whether the conversion of an instruction writes its destination exactly once, after reading all its sources.
	/// </summary>
	private bool WritesDestinationOnce(SpirvInstruction instruction)
	{
		switch (instruction.Op)
		{
			case SpirvOp.VectorShuffle:
			case SpirvOp.CompositeConstruct:
			case SpirvOp.CompositeInsert:
			case SpirvOp.CompositeExtract:
			case SpirvOp.CopyObject:
			case SpirvOp.Bitcast:
			case SpirvOp.UConvert:
			case SpirvOp.SConvert:
			case SpirvOp.FConvert:
			case SpirvOp.Any:
			case SpirvOp.All:
			case SpirvOp.VectorExtractDynamic:
			case SpirvOp.VectorTimesMatrix:
			case SpirvOp.MatrixTimesVector:
			case SpirvOp.FunctionCall:
			case SpirvOp.Phi:
			case SpirvOp.Load:
				return false;
			default:
				return SpirvOpInfo.HasResultType(instruction.Op) && module.GetValueType(instruction[1]) is { } type && GetComponentCount(type) > 0;
		}
	}

	/// <summary>
	/// Whether a shuffle keeps the components of a whole-variable load of <paramref name="root"/> in place and takes the
	/// others from a second vector, which is a partial assignment of the variable.
	/// </summary>
	private bool IsPartialStoreShuffle(SpirvInstruction shuffle, uint root)
	{
		if (shuffle.Op != SpirvOp.VectorShuffle || GetShuffleSource(shuffle) is not null)
		{
			return false;
		}
		for (int side = 0; side < 2; side++)
		{
			uint source = shuffle[2 + side];
			if (!aliasLoads.Contains(source) || !module.Definitions.TryGetValue(source, out SpirvInstruction? load) || load.Op != SpirvOp.Load || load[2] != root)
			{
				continue;
			}
			int firstCount = module.GetValueType(shuffle[2]) is { } firstType ? GetComponentCount(firstType) : 0;
			int count = shuffle.OperandCount - 4;
			if (module.GetValueType(source) is not { } sourceType || GetComponentCount(sourceType) != count)
			{
				return false;
			}
			for (int lane = 0; lane < count; lane++)
			{
				uint component = shuffle[4 + lane];
				bool fromSource = side == 0 ? component < firstCount : component >= firstCount;
				int sourceLane = side == 0 ? (int)component : (int)component - firstCount;
				if (fromSource && sourceLane != lane)
				{
					return false;
				}
			}
			return true;
		}
		return false;
	}

	/// <summary>
	/// The constant indices of an access chain from its variable, or null when an index is dynamic or the chain cannot be traced.
	/// </summary>
	private List<uint>? TryGetStaticPathIndices(uint pointer)
	{
		List<uint> indices = [];
		for (int depth = 0; depth < 64; depth++)
		{
			if (!module.Definitions.TryGetValue(pointer, out SpirvInstruction? definition))
			{
				return null;
			}
			switch (definition.Op)
			{
				case SpirvOp.Variable:
					indices.Reverse();
					return indices;
				case SpirvOp.AccessChain:
				case SpirvOp.InBoundsAccessChain:
					for (int i = definition.OperandCount - 1; i >= 3; i--)
					{
						if (!module.TryGetConstantValue(definition[i], out uint constant))
						{
							return null;
						}
						indices.Add(constant);
					}
					pointer = definition[2];
					break;
				default:
					return null;
			}
		}
		return null;
	}

	/// <summary>
	/// The access path of a pointer with constant indices, which works before the access chain itself is converted.
	/// </summary>
	private AccessPath? TryGetStaticPath(uint pointer)
	{
		if (paths.TryGetValue(pointer, out AccessPath? path))
		{
			return path;
		}
		uint root = GetRoot(pointer);
		if (root == 0 || !variables.ContainsKey(root) || TryGetStaticPathIndices(pointer) is not { } indices)
		{
			return null;
		}
		return new AccessPath(root, indices.Select(PathIndex.FromConstant).ToArray());
	}

	/// <summary>
	/// Whether a pointer is component <paramref name="lane"/> of the position output, from the declarations alone.
	/// </summary>
	private bool IsStaticPositionLane(uint pointer, int lane)
	{
		uint root = GetRoot(pointer);
		if (root == 0 || TryGetStaticPathIndices(pointer) is not { } indices || !module.Definitions.TryGetValue(root, out SpirvInstruction? variable)
			|| (SpirvStorageClass)variable[2] != SpirvStorageClass.Output)
		{
			return false;
		}
		SpirvType type = module.GetType(module.GetType(variable[0]).ElementType);
		if (type.Kind == SpirvTypeKind.Struct)
		{
			return indices.Count == 2 && indices[1] == lane && indices[0] < type.Members.Length
				&& module.GetMemberDecorationValue(type.Id, (int)indices[0], SpirvDecoration.BuiltIn) == (uint)SpirvBuiltIn.Position;
		}
		return indices.Count == 1 && indices[0] == lane && module.GetDecorationValue(root, SpirvDecoration.BuiltIn) == (uint)SpirvBuiltIn.Position;
	}

	/// <summary>
	/// Whether a store is the Y flip of the position (it stores the negated Y it loaded), checked from the declarations.
	/// </summary>
	private bool IsStaticPositionFlip(SpirvInstruction store)
	{
		return entryPoint.Model == SpirvExecutionModel.Vertex && IsStaticPositionLane(store[0], 1)
			&& module.Definitions.TryGetValue(store[1], out SpirvInstruction? negate) && negate.Op == SpirvOp.FNegate
			&& module.Definitions.TryGetValue(negate[2], out SpirvInstruction? load) && load.Op == SpirvOp.Load && IsStaticPositionLane(load[2], 1);
	}

	/// <summary>
	/// Marks the load and negation of the position's Y flip as not to be converted when nothing else uses them, because the
	/// flip itself is removed.
	/// </summary>
	private void FindFlipInstructions(SpirvFunction function, Dictionary<uint, List<(uint Block, int Index)>> uses)
	{
		foreach (SpirvBlock block in function.Blocks)
		{
			if (block.Terminator.Op != SpirvOp.Return)
			{
				continue;
			}
			for (int j = block.Instructions.Count - 1; j >= 0; j--)
			{
				SpirvInstruction store = block.Instructions[j];
				if (store.Op != SpirvOp.Store || !IsStaticPositionFlip(store))
				{
					continue;
				}
				uint negate = store[1];
				uint load = module.Definitions[negate][2];
				if (uses.TryGetValue(negate, out List<(uint, int)>? negateUses) && negateUses.Count == 1
					&& uses.TryGetValue(load, out List<(uint, int)>? loadUses) && loadUses.Count == 1)
				{
					skipped.Add(negate);
					skipped.Add(load);
				}
				break;
			}
		}
	}

	/// <summary>
	/// Sets every phi register to zero at the start.
	/// </summary>
	/// <remarks>
	/// FXC rejects a variable it cannot prove written on every path before a read (X4000), and the copies that implement a phi
	/// sit in different branches, which its analysis does not always follow. The extra writes are removed by the compiler.
	/// </remarks>
	private void InitializePhis()
	{
		foreach (List<SpirvInstruction> phis in phisByBlock.Values)
		{
			foreach (SpirvInstruction phi in phis)
			{
				UsilOperand register = Copy(values[phi[1]].Operand!);
				EmitMove(register, FloatImmediate(0.0f, register.Mask.Length));
			}
		}
	}

	/// <summary>
	/// Loads one component of a vector variable at a dynamic index: the whole vector, then a chain of conditional moves.
	/// </summary>
	private bool TryLoadDynamicComponent(AccessPath path, SpirvInstruction instruction)
	{
		if (path.Indices.Length == 0 || path.Indices[^1].IsConstant)
		{
			return false;
		}
		AccessPath vectorPath = path with { Indices = path.Indices[..^1] };
		if (GetLocation(vectorPath, out _) is not { } vector || vector.Mask.Length < 2)
		{
			return false;
		}
		UsilOperand copy = NewTemporary(vector.Mask.Length);
		EmitMove(copy, vector);
		UsilOperand dest = DefineResult(instruction);
		EmitMove(dest, Select(Copy(copy), [0]));
		for (int lane = 1; lane < vector.Mask.Length; lane++)
		{
			UsilOperand condition = NewTemporary(1);
			EmitInteger(UsilInstructionType.Equal, false, condition, Read(path.Indices[^1].Id, 1), IntImmediate(lane));
			Emit(UsilInstructionType.MoveConditional, Copy(dest), Copy(condition), Select(Copy(copy), [lane]), Copy(dest));
		}
		return true;
	}

	/// <summary>
	/// Numbers the temporary registers that are used densely, in order of first use.
	/// </summary>
	private void RenumberTemporaries()
	{
		Dictionary<int, int> map = [];
		foreach (UsilInstruction instruction in Program.Instructions)
		{
			if (instruction.DestOperand is not null)
			{
				Renumber(instruction.DestOperand, map);
			}
			foreach (UsilOperand source in instruction.SrcOperands)
			{
				Renumber(source, map);
			}
		}
		temporaryCount = map.Count;
	}

	private static void Renumber(UsilOperand operand, Dictionary<int, int> map)
	{
		if (operand.OperandType == UsilOperandType.TempRegister)
		{
			if (!map.TryGetValue(operand.RegisterIndex, out int number))
			{
				number = map.Count;
				map.Add(operand.RegisterIndex, number);
			}
			operand.RegisterIndex = number;
		}
		if (operand.ArrayRelative is not null)
		{
			Renumber(operand.ArrayRelative, map);
		}
		foreach (UsilOperand child in operand.Children)
		{
			Renumber(child, map);
		}
	}
}
