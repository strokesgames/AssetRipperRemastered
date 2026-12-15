using AssetRipper.ShaderDecompiler.Usil;

namespace AssetRipper.ShaderDecompiler.Vulkan;

internal sealed partial class SpirvToUsil
{
	/// <summary>
	/// The largest constant that <see cref="SplitIndexOffset"/> moves out of a dynamic index.
	/// </summary>
	private const int MaxFoldedIndexOffset = 4096;

	/// <summary>
	/// The number of additions, bitcasts and copies <see cref="SplitIndexOffset"/> looks through.
	/// </summary>
	private const int MaxFoldedIndexDepth = 8;

	/// <summary>
	/// Splits a dynamic array index of the form <c>i + c</c>, with a constant <c>c</c>, into the dynamic part <c>i</c> and
	/// <c>c</c>.
	/// </summary>
	/// <remarks>
	/// <para>
	/// HLSLcc stores a matrix array in a uniform block as an array of vec4 and reads row <c>r</c> of matrix <c>i</c> as
	/// <c>m[i * 4 + r]</c>, so glslang adds the row to the dynamic index. FXC keeps the two apart (<c>cb[r0.x + 1]</c>), and
	/// the constant buffer naming relies on that: it divides the dynamic part by the rows of a matrix to get the element and
	/// takes the static part as the row. Left in the dynamic part, the row is lost, and every row of the matrix reads the
	/// first one; this is how cascaded shadow coordinates (<c>_MainLightWorldToShadow[cascadeIndex]</c>) came out wrong.
	/// </para>
	/// <para>
	/// The dynamic part <c>i</c> is read directly when it cannot change before the access: a value computed once, an input or
	/// a constant buffer read. HLSLcc usually keeps <c>i</c> in a variable, which a later store could change, so then the
	/// index itself is read and the constant subtracted from it again where the access is.
	/// </para>
	/// </remarks>
	/// <param name="index">The id of the dynamic index.</param>
	/// <returns>The id to read, the constant for the static offset (0 when nothing was split off), and the constant to subtract
	/// from the value read.</returns>
	private (uint Index, int Constant, int Subtracted) SplitIndexOffset(uint index)
	{
		uint current = index;
		uint user = index;
		int constant = 0;
		for (int depth = 0; depth < MaxFoldedIndexDepth; depth++)
		{
			if (!module.Definitions.TryGetValue(current, out SpirvInstruction? definition) || !IsScalarInteger(definition))
			{
				break;
			}
			uint next;
			int addend;
			if (definition.Op == SpirvOp.IAdd && TryGetIndexConstant(definition[3], out addend))
			{
				next = definition[2];
			}
			else if (definition.Op == SpirvOp.IAdd && TryGetIndexConstant(definition[2], out addend))
			{
				next = definition[3];
			}
			else if (definition.Op is SpirvOp.Bitcast or SpirvOp.CopyObject && module.GetValueType(definition[2]) is { } sourceType
				&& sourceType.Kind == SpirvTypeKind.Int && sourceType.Width == 32)
			{
				next = definition[2];
				addend = 0;
			}
			else
			{
				break;
			}
			if (constant > MaxFoldedIndexOffset - addend)
			{
				break;
			}
			constant += addend;
			user = current;
			current = next;
		}
		if (constant == 0)
		{
			return (index, 0, 0);
		}
		return IsStableIndex(current) || IsUnchangedUntilAccess(current, user, index) ? (current, constant, 0) : (index, constant, constant);
	}

	/// <summary>
	/// Whether the in-place read <paramref name="value"/> still holds at every load that <paramref name="index"/> indexes:
	/// <paramref name="user"/>, the instruction that reads it, every access chain with the index and every load through those
	/// chains are in one block, and nothing in between stores to memory.
	/// </summary>
	/// <remarks>
	/// The read is valid at <paramref name="user"/> (see <see cref="FindAliasLoads"/>), so it is valid at the loads when no
	/// store comes between. That is HLSLcc's <c>m[u_xlati0.x + 1]</c>, written in one expression.
	/// </remarks>
	private bool IsUnchangedUntilAccess(uint value, uint user, uint index)
	{
		if (!aliasLoads.Contains(value) && !(module.Definitions.TryGetValue(value, out SpirvInstruction? extract) && extract.Op == SpirvOp.CompositeExtract))
		{
			return false;
		}
		BuildUseIndex();
		if (!definitionSites!.TryGetValue(user, out (SpirvBlock Block, int Index) site))
		{
			return false;
		}
		SpirvBlock block = site.Block;
		HashSet<uint> chains = [];
		int last = -1;
		for (int i = site.Index + 1; i < block.Instructions.Count; i++)
		{
			SpirvInstruction instruction = block.Instructions[i];
			if (instruction.Op is SpirvOp.AccessChain or SpirvOp.InBoundsAccessChain && UsesId(instruction, index))
			{
				chains.Add(instruction[1]);
			}
			else if (instruction.Op == SpirvOp.Load && chains.Contains(instruction[2]))
			{
				last = i;
			}
		}
		if (last < 0 || chainUseCounts!.GetValueOrDefault(index) != chains.Count || chains.Any(c => CountUses(c) != CountLoadsInBlock(block, c)))
		{
			return false;
		}
		for (int i = site.Index + 1; i < last; i++)
		{
			if (block.Instructions[i].Op is SpirvOp.Store or SpirvOp.CopyMemory or SpirvOp.FunctionCall)
			{
				return false;
			}
		}
		return true;
	}

	/// <summary>
	/// The number of instructions in function bodies that read each id, see <see cref="BuildUseIndex"/>.
	/// </summary>
	private Dictionary<uint, int>? useCounts;

	/// <summary>
	/// The number of access chains in function bodies that index with each id.
	/// </summary>
	private Dictionary<uint, int>? chainUseCounts;

	/// <summary>
	/// The block and position of the instruction that defines each id in a function body.
	/// </summary>
	private Dictionary<uint, (SpirvBlock Block, int Index)>? definitionSites;

	/// <summary>
	/// Counts the uses of every id and records where each is defined, once per conversion: the questions about uses come
	/// once per uniform access of a program, which would otherwise scan the module each time.
	/// </summary>
	private void BuildUseIndex()
	{
		if (useCounts is not null)
		{
			return;
		}
		useCounts = [];
		chainUseCounts = [];
		definitionSites = [];
		List<uint> seen = [];
		foreach (SpirvBlock block in blocks.Values)
		{
			for (int position = 0; position < block.Instructions.Count; position++)
			{
				SpirvInstruction instruction = block.Instructions[position];
				if (SpirvOpInfo.HasResultType(instruction.Op) && SpirvOpInfo.HasResult(instruction.Op) && instruction.OperandCount > 1)
				{
					definitionSites[instruction[1]] = (block, position);
				}
				bool chain = instruction.Op is SpirvOp.AccessChain or SpirvOp.InBoundsAccessChain;
				(int first, int end) = GetIdOperandRange(instruction);
				seen.Clear();
				for (int i = first; i < end; i++)
				{
					uint id = instruction[i];
					if (seen.Contains(id))
					{
						continue;
					}
					seen.Add(id);
					useCounts[id] = useCounts.GetValueOrDefault(id) + 1;
					if (chain)
					{
						chainUseCounts[id] = chainUseCounts.GetValueOrDefault(id) + 1;
					}
				}
			}
		}
	}

	/// <summary>
	/// The number of instructions in function bodies that read <paramref name="id"/>.
	/// </summary>
	private int CountUses(uint id)
	{
		BuildUseIndex();
		return useCounts!.GetValueOrDefault(id);
	}

	private static int CountLoadsInBlock(SpirvBlock block, uint pointer)
	{
		return block.Instructions.Count(i => i.Op == SpirvOp.Load && i[2] == pointer);
	}

	/// <summary>
	/// The index <paramref name="value"/> minus <paramref name="subtracted"/>, computed in a new temporary when that is not 0.
	/// </summary>
	private UsilOperand SubtractIndexOffset(UsilOperand value, int subtracted)
	{
		if (subtracted == 0)
		{
			return value;
		}
		UsilOperand result = NewTemporary(1);
		EmitInteger(UsilInstructionType.Subtract, false, result, value, IntImmediate(subtracted));
		return Copy(result);
	}

	/// <summary>
	/// Whether an instruction produces a 32-bit integer scalar.
	/// </summary>
	private bool IsScalarInteger(SpirvInstruction definition)
	{
		if (!SpirvOpInfo.HasResultType(definition.Op) || definition.OperandCount < 2)
		{
			return false;
		}
		SpirvType type = module.GetType(definition[0]);
		return type.Kind == SpirvTypeKind.Int && type.Width == 32;
	}

	/// <summary>
	/// Reads a small non-negative integer constant. Specialization constants are left alone, because their value can change.
	/// </summary>
	private bool TryGetIndexConstant(uint id, out int value)
	{
		if (module.Definitions.TryGetValue(id, out SpirvInstruction? definition) && definition.Op == SpirvOp.Constant
			&& module.TryGetConstantValue(id, out uint bits) && bits <= MaxFoldedIndexOffset)
		{
			value = (int)bits;
			return true;
		}
		value = 0;
		return false;
	}

	/// <summary>
	/// Whether the value of <paramref name="id"/> has been converted and keeps its value until a later instruction reads it.
	/// </summary>
	private bool IsStableIndex(uint id)
	{
		if (aliasLoads.Contains(id) || !values.TryGetValue(id, out SpirvValue? value) || value.Operand is not { } operand)
		{
			return false;
		}
		return operand.OperandType switch
		{
			UsilOperandType.ImmediateInt or UsilOperandType.InputRegister => true,
			UsilOperandType.ConstantBuffer => operand.ArrayRelative is null,
			UsilOperandType.TempRegister => !variableRegisters.Contains(operand.RegisterIndex),
			_ => false,
		};
	}
}
