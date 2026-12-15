using AssetRipper.ShaderDecompiler.Dxil.Llvm;
using AssetRipper.ShaderDecompiler.Usil;

namespace AssetRipper.ShaderDecompiler.Dxil;

/// <summary>
/// The LLVM vector instructions: insertelement, extractelement and shufflevector.
/// </summary>
/// <remarks>
/// DXC scalarizes almost everything, but vector values can still reach these instructions. A vector is kept as one operand
/// per element (see <see cref="DxilLanesSlot"/>), so building, shuffling and reading vectors with constant indices only
/// moves operands around. A dynamic index selects its element with conditional moves, which is what FXC emits for a
/// dynamically indexed vector too.
/// </remarks>
internal sealed partial class DxilToUsil
{
	/// <summary>
	/// The most elements of a vector the converter keeps; DXIL vectors have at most four.
	/// </summary>
	private const int MaxVectorElements = 16;

	private void ConvertInsertElement(LlvmInstruction instruction)
	{
		// insertelement(vector, element, index)
		if (GetLanes(instruction.Operands[0]) is not { } lanes)
		{
			Unsupported(instruction, "insertelement into this vector");
			return;
		}
		if (TryGetInteger(instruction.Operands[2], out long index))
		{
			if (index >= 0 && index < lanes.Length)
			{
				lanes[index] = Read(instruction.Operands[1]);
			}
			slots[instruction] = new DxilLanesSlot(lanes);
			return;
		}
		UsilOperand dynamic = Read(instruction.Operands[2]);
		for (int i = 0; i < lanes.Length; i++)
		{
			UsilOperand test = AllocateLane();
			Emit(UsilInstructionType.Equal, test, new UsilOperand(dynamic), new UsilOperand(i)).IsIntVariant = true;
			UsilOperand selected = AllocateLane();
			Emit(UsilInstructionType.MoveConditional, selected, new UsilOperand(test), Read(instruction.Operands[1]), lanes[i]);
			lanes[i] = new UsilOperand(selected);
		}
		slots[instruction] = new DxilLanesSlot(lanes);
	}

	private void ConvertExtractElement(LlvmInstruction instruction)
	{
		// extractelement(vector, index)
		if (GetLanes(instruction.Operands[0]) is not { Length: > 0 } lanes)
		{
			Unsupported(instruction, "extractelement from this vector");
			return;
		}
		if (TryGetInteger(instruction.Operands[1], out long index))
		{
			slots[instruction] = new DxilOperandSlot(index >= 0 && index < lanes.Length ? lanes[index] : Zero(instruction.Type));
			return;
		}
		UsilOperand dynamic = Read(instruction.Operands[1]);
		UsilOperand result = lanes[0];
		for (int i = 1; i < lanes.Length; i++)
		{
			UsilOperand test = AllocateLane();
			Emit(UsilInstructionType.Equal, test, new UsilOperand(dynamic), new UsilOperand(i)).IsIntVariant = true;
			UsilOperand selected = AllocateLane();
			Emit(UsilInstructionType.MoveConditional, selected, new UsilOperand(test), lanes[i], result);
			result = new UsilOperand(selected);
		}
		slots[instruction] = new DxilOperandSlot(result);
	}

	private void ConvertShuffleVector(LlvmInstruction instruction)
	{
		// shufflevector(first, second, mask): the mask picks from the elements of both, an undefined position is undefined.
		UsilOperand[]? first = GetLanes(instruction.Operands[0]);
		UsilOperand[]? second = GetLanes(instruction.Operands[1]);
		LlvmValue mask = instruction.Operands[2];
		int count = (int)Math.Min(mask.Type.Count, MaxVectorElements);
		if (first is null || second is null || mask is not LlvmConstant maskConstant || count <= 0)
		{
			Unsupported(instruction, "shufflevector with these operands");
			return;
		}
		UsilOperand[] result = new UsilOperand[count];
		for (int i = 0; i < count; i++)
		{
			long selector = GetMaskElement(maskConstant, i);
			result[i] = selector switch
			{
				>= 0 when selector < first.Length => new UsilOperand(first[selector]),
				>= 0 when selector - first.Length < second.Length => new UsilOperand(second[selector - first.Length]),
				_ => Zero(instruction.Type.ElementType ?? instruction.Type),
			};
		}
		slots[instruction] = new DxilLanesSlot(result);
	}

	/// <summary>
	/// Element <paramref name="index"/> of a constant shuffle mask, or -1 when it is undefined.
	/// </summary>
	private static long GetMaskElement(LlvmConstant mask, int index)
	{
		switch (mask.Kind)
		{
			case LlvmConstantKind.Data when index < mask.Data.Length:
				return (long)mask.Data[index];
			case LlvmConstantKind.Aggregate when index < mask.Elements.Length:
				return mask.Elements[index] is LlvmConstant { Kind: LlvmConstantKind.Integer } element ? element.IntegerValue : -1;
			case LlvmConstantKind.Null:
				return 0;
			default:
				return -1;
		}
	}

	/// <summary>
	/// The elements of a vector value as operands, each a new copy, or null when the value is not a vector the converter
	/// holds.
	/// </summary>
	private UsilOperand[]? GetLanes(LlvmValue value)
	{
		if (value.Type.Kind != LlvmTypeKind.Vector || value.Type.Count is <= 0 or > MaxVectorElements)
		{
			return null;
		}
		int count = (int)value.Type.Count;
		LlvmType elementType = value.Type.ElementType ?? value.Type;
		if (slots.GetValueOrDefault(value) is DxilLanesSlot vector)
		{
			return vector.Lanes.Select(l => new UsilOperand(l)).ToArray();
		}
		if (value is not LlvmConstant constant)
		{
			return null;
		}
		UsilOperand[] lanes = new UsilOperand[count];
		for (int i = 0; i < count; i++)
		{
			lanes[i] = constant.Kind switch
			{
				LlvmConstantKind.Aggregate when i < constant.Elements.Length && constant.Elements[i] is LlvmConstant element => Immediate(element),
				LlvmConstantKind.Data when i < constant.Data.Length => ImmediateBits(elementType, constant.Data[i]),
				_ => Zero(elementType),
			};
		}
		return lanes;
	}

	private static UsilOperand ImmediateBits(LlvmType elementType, ulong bits)
	{
		LlvmConstant element = new(elementType, elementType.IsFloatingPoint ? LlvmConstantKind.Float : LlvmConstantKind.Integer);
		element.Bits = bits;
		return Immediate(element);
	}

	private static UsilOperand Zero(LlvmType type)
	{
		return type.IsFloatingPoint ? new UsilOperand(0f) : new UsilOperand(0);
	}
}
