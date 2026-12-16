using AssetRipper.ShaderDecompiler.Usil;

namespace AssetRipper.ShaderDecompiler.Vulkan;

internal sealed partial class SpirvToUsil
{
	/// <summary>
	/// The SPIR-V generator number of DXC, in the high half of the module's generator word.
	/// </summary>
	private const uint DxcGenerator = 14;

	/// <summary>
	/// The place of a scalar or vector in a storage buffer.
	/// </summary>
	/// <param name="Element">The element index of a structured buffer, or null for a byte address buffer.</param>
	/// <param name="ByteOffset">The byte offset in the element, or the byte address in a byte address buffer.</param>
	/// <param name="Count">The number of 32-bit words.</param>
	private sealed record class StorageAddress(UsilOperand? Element, UsilOperand ByteOffset, int Count);

	/// <summary>
	/// Whether DXC wrote the module. Its storage buffers keep their element types; HLSLcc's hold 32-bit words.
	/// </summary>
	private bool IsDxcModule => module.Generator >> 16 == DxcGenerator;

	/// <summary>
	/// Whether a storage buffer whose elements are single 32-bit words is a byte address buffer rather than a structured
	/// buffer of words.
	/// </summary>
	/// <remarks>
	/// HLSLcc writes byte address buffers as word arrays and structured buffers as arrays of word structs. DXC writes both
	/// as word arrays; a byte address buffer is the one it indexes by byte address shifted right by 2, so a buffer whose
	/// indices come from such a shift is taken for one. A structured buffer of words is the common case in Unity.
	/// </remarks>
	private bool IsByteAddressBuffer(uint variable)
	{
		if (!IsDxcModule)
		{
			return true;
		}
		foreach (SpirvInstruction instruction in module.Instructions)
		{
			if (instruction.Op is SpirvOp.AccessChain or SpirvOp.InBoundsAccessChain && instruction.OperandCount >= 5 && instruction[2] == variable
				&& IsShiftedByteAddress(instruction[4]))
			{
				return true;
			}
		}
		return false;
	}

	/// <summary>
	/// Whether an index is a byte address shifted right by 2, possibly plus a constant word.
	/// </summary>
	private bool IsShiftedByteAddress(uint index)
	{
		for (int depth = 0; depth < MaxFoldedIndexDepth && module.Definitions.TryGetValue(index, out SpirvInstruction? definition); depth++)
		{
			switch (definition.Op)
			{
				case SpirvOp.ShiftRightLogical:
				case SpirvOp.ShiftRightArithmetic:
					return module.TryGetConstantValue(definition[3], out uint shift) && shift == 2;
				case SpirvOp.IAdd:
					index = module.IsConstant(definition[3]) ? definition[2] : definition[3];
					break;
				case SpirvOp.Bitcast:
				case SpirvOp.CopyObject:
					index = definition[2];
					break;
				default:
					return false;
			}
		}
		return false;
	}

	/// <summary>
	/// The size in bytes of an element type of a DXC structured buffer, or 0 when it holds anything other than 32-bit scalars.
	/// </summary>
	private int GetStorageElementSize(SpirvType type)
	{
		EnsureStack();
		switch (type.Kind)
		{
			case SpirvTypeKind.Int:
			case SpirvTypeKind.Float:
				return type.Width == 32 ? 4 : 0;
			case SpirvTypeKind.Vector:
				return GetStorageElementSize(module.GetType(type.ElementType)) * type.Count;
			case SpirvTypeKind.Matrix:
			case SpirvTypeKind.Array:
				return GetStorageElementSize(module.GetType(type.ElementType)) > 0 ? 1 : 0;
			case SpirvTypeKind.Struct:
				return type.Members.All(m => GetStorageElementSize(module.GetType(m)) > 0) ? 1 : 0;
			default:
				return 0;
		}
	}

	/// <summary>
	/// Finds the place an access chain into a storage buffer points to.
	/// </summary>
	/// <remarks>
	/// The chains have three shapes: <c>[0, word]</c> into a byte address buffer, <c>[0, element, 0, word]</c> into HLSLcc's
	/// structured buffers of word structs, and <c>[0, element, ...]</c> into DXC's structured buffers, whose remaining indices
	/// select members, array elements, matrix columns and vector components by their offsets.
	/// </remarks>
	/// <returns>The buffer, or null when the chain cannot be represented.</returns>
	private UsilResource? TryGetStorageAddress(Variable variable, AccessPath path, out StorageAddress address)
	{
		address = new StorageAddress(null, IntImmediate(0, 1, UsilValueKind.UInt), 0);
		Dictionary<int, UsilResource> views = variable.Writable ? Program.Uavs : Program.Resources;
		if (!views.TryGetValue(variable.Register, out UsilResource? resource) || path.Indices.Length < 2 || !path.Indices[0].IsConstant || path.Indices[0].Constant != 0)
		{
			return null;
		}
		SpirvType array = module.GetType(variable.Type.Members[0]);
		SpirvType element = module.GetType(array.ElementType);
		if (resource.Type == UsilResourceType.ByteAddressBuffer)
		{
			if (path.Indices.Length != 2)
			{
				return null;
			}
			address = new StorageAddress(null, TryGetRawByteAddress(path.Indices[1]) ?? WordToByteOffset(path.Indices[1], 0), 1);
			return resource;
		}
		UsilOperand elementIndex = IndexOperand(path.Indices[1]);
		if (!IsDxcModule || (IsWordStruct(element) && path.Indices.Length == 4))
		{
			// HLSLcc: [0, element, 0, word], or a structured buffer of words: [0, element].
			if (path.Indices.Length == 2 && element.IsScalar)
			{
				address = new StorageAddress(elementIndex, IntImmediate(0, 1, UsilValueKind.UInt), 1);
				return resource;
			}
			if (path.Indices.Length != 4 || !path.Indices[2].IsConstant || path.Indices[2].Constant != 0)
			{
				return null;
			}
			address = new StorageAddress(elementIndex, WordToByteOffset(path.Indices[3], 0), 1);
			return resource;
		}

		// DXC: member offsets within the element, constant except for array indices.
		int offset = 0;
		UsilOperand? dynamic = null;
		SpirvType type = element;
		uint parent = 0;
		int member = 0;
		for (int i = 2; i < path.Indices.Length; i++)
		{
			PathIndex index = path.Indices[i];
			switch (type.Kind)
			{
				case SpirvTypeKind.Struct when index.IsConstant && index.Constant < type.Members.Length:
					offset += (int)(module.GetMemberDecorationValue(type.Id, (int)index.Constant, SpirvDecoration.Offset) ?? 0);
					parent = type.Id;
					member = (int)index.Constant;
					type = module.GetType(type.Members[(int)index.Constant]);
					break;
				case SpirvTypeKind.Array:
					{
						int stride = (int)(module.GetDecorationValue(type.Id, SpirvDecoration.ArrayStride) ?? 0);
						if (stride <= 0 || stride % 4 != 0)
						{
							return null;
						}
						if (index.IsConstant)
						{
							offset += (int)index.Constant * stride;
						}
						else if (dynamic is null)
						{
							dynamic = NewTemporary(1);
							EmitInteger(UsilInstructionType.Multiply, true, dynamic, Read(index.Id, 1), IntImmediate(stride, 1, UsilValueKind.UInt));
							dynamic = Copy(dynamic);
						}
						else
						{
							return null;
						}
						type = module.GetType(type.ElementType);
					}
					break;
				case SpirvTypeKind.Matrix when index.IsConstant && !module.HasMemberDecoration(parent, member, SpirvDecoration.RowMajor):
					offset += (int)index.Constant * (int)(module.GetMemberDecorationValue(parent, member, SpirvDecoration.MatrixStride) ?? 16);
					type = module.GetType(type.ElementType);
					break;
				case SpirvTypeKind.Vector when index.IsConstant:
					offset += (int)index.Constant * 4;
					type = module.GetType(type.ElementType);
					break;
				default:
					return null;
			}
		}
		int count = GetComponentCount(type);
		if (count == 0 || GetScalarType(type).Width != 32)
		{
			return null;
		}
		UsilOperand byteOffset;
		if (dynamic is null)
		{
			byteOffset = IntImmediate(offset, 1, UsilValueKind.UInt);
		}
		else if (offset == 0)
		{
			byteOffset = dynamic;
		}
		else
		{
			byteOffset = NewTemporary(1);
			EmitInteger(UsilInstructionType.Add, true, byteOffset, dynamic, IntImmediate(offset, 1, UsilValueKind.UInt));
			byteOffset = Copy(byteOffset);
		}
		address = new StorageAddress(elementIndex, byteOffset, count);
		return resource;
	}

	/// <summary>
	/// Stores a scalar or vector of 32-bit words to a writable storage buffer, the counterpart of <see cref="TryLoadStorage"/>:
	/// <c>buffer[element].data[dword] = value</c> for a structured buffer, <c>Store</c> at the byte address for a byte address
	/// buffer.
	/// </summary>
	/// <returns>Whether the store was converted.</returns>
	private bool TryStoreStorage(Variable variable, AccessPath path, SpirvValue value)
	{
		if (!variable.Writable || value.Operand is null || TryGetStorageAddress(variable, path, out StorageAddress address) is not { } resource)
		{
			return false;
		}
		// The buffer's mask holds the written dwords, counted from the byte offset.
		UsilOperand buffer = RegisterOperand(UsilOperandType.UavRegister, variable.Register, Lanes(address.Count));
		UsilOperand stored = Resize(value.Operand, address.Count);
		if (resource.Type == UsilResourceType.StructuredBuffer)
		{
			Emit(UsilInstructionType.StoreStructured, null, buffer, address.Element!, address.ByteOffset, stored);
		}
		else
		{
			Emit(UsilInstructionType.StoreRaw, null, buffer, address.ByteOffset, stored);
		}
		NeedsShaderModel5 = true;
		return true;
	}

	/// <summary>
	/// Whether a structured buffer element is HLSLcc's struct of one array of 32-bit words.
	/// </summary>
	private bool IsWordStruct(SpirvType element)
	{
		return element.Kind == SpirvTypeKind.Struct && element.Members.Length == 1 && module.GetType(element.Members[0]) is { Kind: SpirvTypeKind.Array } words
			&& module.GetType(words.ElementType) is { IsScalar: true, Width: 32 };
	}

	private UsilOperand IndexOperand(PathIndex index)
	{
		return index.IsConstant ? IntImmediate((int)index.Constant, 1, UsilValueKind.UInt) : Read(index.Id, 1);
	}

	/// <summary>
	/// Four times a word index plus <paramref name="extra"/> bytes.
	/// </summary>
	private UsilOperand WordToByteOffset(PathIndex word, int extra)
	{
		if (word.IsConstant)
		{
			return IntImmediate(checked((int)word.Constant * 4 + extra), 1, UsilValueKind.UInt);
		}
		UsilOperand byteOffset = NewTemporary(1);
		EmitInteger(UsilInstructionType.ShiftLeft, true, byteOffset, Read(word.Id, 1), IntImmediate(2, 1, UsilValueKind.UInt));
		return Copy(byteOffset);
	}

	/// <summary>
	/// Converts an atomic operation on a storage buffer word or a storage image texel to the Interlocked function it was
	/// compiled from.
	/// </summary>
	/// <remarks>
	/// InterlockedExchange and InterlockedCompareExchange need their <c>original_value</c> argument even when nothing reads
	/// it, so an exchange or a store whose result is unused still writes it to a scratch register. A compare-exchange whose
	/// result is unused is InterlockedCompareStore, which DXBC's <c>atomic_cmp_store</c> was compiled from. A float atomic
	/// (a load, store or exchange) on a buffer moves the bits through the buffer's uint word; storage images keep their
	/// typed view, on which Direct3D has no float atomics, so a float atomic on an image is not converted.
	/// </remarks>
	/// <returns>Whether the operation was converted.</returns>
	private bool TryConvertAtomic(SpirvInstruction instruction)
	{
		bool hasResult = instruction.Op != SpirvOp.AtomicStore;
		uint pointer = hasResult ? instruction[2] : instruction[0];
		UsilValueKind kind = hasResult ? GetKind(GetResultType(instruction)) : GetValue(instruction[3]).Kind;
		if (kind == UsilValueKind.Float && (IsImageTexel(pointer) || instruction.Op is not (SpirvOp.AtomicExchange or SpirvOp.AtomicLoad or SpirvOp.AtomicStore)))
		{
			return false;
		}
		(UsilOperand View, UsilOperand Address)? target = GetAtomicTarget(pointer);
		if (target is not { } place)
		{
			return false;
		}
		bool signed = instruction.Op is SpirvOp.AtomicSMin or SpirvOp.AtomicSMax;
		UsilValueKind valueKind = signed ? UsilValueKind.Int : kind == UsilValueKind.Float ? UsilValueKind.UInt : kind;
		bool used = hasResult && IsUsed(instruction[1]);
		(string Name, UsilOperand[] Values)? call = instruction.Op switch
		{
			SpirvOp.AtomicIAdd => ("InterlockedAdd", [Read(instruction[5], 1)]),
			SpirvOp.AtomicISub => ("InterlockedAdd", [Negate(Read(instruction[5], 1))]),
			SpirvOp.AtomicIIncrement => ("InterlockedAdd", [IntImmediate(1, 1, kind)]),
			SpirvOp.AtomicIDecrement => ("InterlockedAdd", [IntImmediate(-1, 1, kind)]),
			SpirvOp.AtomicSMin or SpirvOp.AtomicUMin => ("InterlockedMin", [Read(instruction[5], 1)]),
			SpirvOp.AtomicSMax or SpirvOp.AtomicUMax => ("InterlockedMax", [Read(instruction[5], 1)]),
			SpirvOp.AtomicAnd => ("InterlockedAnd", [Read(instruction[5], 1)]),
			SpirvOp.AtomicOr => ("InterlockedOr", [Read(instruction[5], 1)]),
			SpirvOp.AtomicXor => ("InterlockedXor", [Read(instruction[5], 1)]),
			SpirvOp.AtomicExchange => ("InterlockedExchange", [Read(instruction[5], 1)]),
			SpirvOp.AtomicCompareExchange or SpirvOp.AtomicCompareExchangeWeak when !used => ("InterlockedCompareStore", [Read(instruction[7], 1), Read(instruction[6], 1)]),
			SpirvOp.AtomicCompareExchange or SpirvOp.AtomicCompareExchangeWeak => ("InterlockedCompareExchange", [Read(instruction[7], 1), Read(instruction[6], 1)]),
			SpirvOp.AtomicLoad => ("InterlockedAdd", [IntImmediate(0, 1, valueKind)]),
			SpirvOp.AtomicStore => ("InterlockedExchange", [Read(instruction[3], 1)]),
			_ => null,
		};
		if (call is not { } operation)
		{
			return false;
		}
		bool needsOriginal = operation.Name is "InterlockedExchange" or "InterlockedCompareExchange";
		UsilValueKind[] argumentKinds = Enumerable.Repeat(valueKind, operation.Values.Length).ToArray();
		UsilIntrinsic intrinsic = new(operation.Name, used || needsOriginal ? valueKind : null, argumentKinds);
		UsilOperand? dest = used ? DefineResult(instruction) : needsOriginal ? NewTemporary(1) : null;
		if (hasResult && !used)
		{
			values[instruction[1]] = CreateZero(GetResultType(instruction));
		}
		UsilInstruction atomic = Emit(UsilInstructionType.UavAtomic, dest, [place.View, place.Address, .. operation.Values]);
		atomic.Intrinsic = intrinsic;
		NeedsShaderModel5 = true;
		return true;
	}

	private static UsilOperand Negate(UsilOperand operand)
	{
		if (operand.OperandType == UsilOperandType.ImmediateInt)
		{
			UsilOperand negated = Copy(operand);
			negated.ImmInt = operand.ImmInt.Select(i => unchecked(-i)).ToArray();
			return negated;
		}
		UsilOperand result = Copy(operand);
		result.Negative = !result.Negative;
		return result;
	}

	/// <summary>
	/// Whether an atomic operation's pointer points to the texel of a storage image.
	/// </summary>
	private bool IsImageTexel(uint pointer)
	{
		return module.Definitions.TryGetValue(pointer, out SpirvInstruction? definition) && definition.Op == SpirvOp.ImageTexelPointer;
	}

	/// <summary>
	/// Whether any instruction reads <paramref name="id"/>.
	/// </summary>
	private bool IsUsed(uint id)
	{
		return CountUses(id) > 0;
	}

	/// <summary>
	/// The view and address an atomic operation's pointer points to: a word of a writable storage buffer (the element index
	/// and byte offset of a structured buffer, or the byte address) or the texel of a storage image.
	/// </summary>
	private (UsilOperand View, UsilOperand Address)? GetAtomicTarget(uint pointer)
	{
		if (module.Definitions.TryGetValue(pointer, out SpirvInstruction? texel) && texel.Op == SpirvOp.ImageTexelPointer)
		{
			Variable imageVariable = variables[ResolvePointer(texel[2]).Root];
			if (imageVariable.Resource is not { Texture: >= 0 } handles || !Program.Uavs.TryGetValue(handles.Texture, out UsilResource? image))
			{
				return null;
			}
			int register = handles.Texture;
			int coordinates = image.IsBuffer ? 1 : image.SampleCoordinateCount;
			return (ResourceOperand(register, 1, true), Read(texel[3], coordinates));
		}
		AccessPath path = ResolvePointer(pointer);
		Variable variable = variables[path.Root];
		if (variable.Kind != VariableKind.StorageBuffer || !variable.Writable || TryGetStorageAddress(variable, path, out StorageAddress address) is not { } resource
			|| address.Count != 1)
		{
			return null;
		}
		UsilOperand view = RegisterOperand(UsilOperandType.UavRegister, variable.Register, [0]);
		if (resource.Type == UsilResourceType.ByteAddressBuffer)
		{
			return (view, address.ByteOffset);
		}
		// The element index and the byte offset, in the lanes the HLSL writer reads them from.
		if (address.Element!.OperandType == UsilOperandType.ImmediateInt && address.ByteOffset.OperandType == UsilOperandType.ImmediateInt)
		{
			UsilOperand constant = IntImmediate(0, 2, UsilValueKind.UInt);
			constant.ImmInt = [address.Element.ImmInt[0], address.ByteOffset.ImmInt[0]];
			return (view, constant);
		}
		UsilOperand packed = NewTemporary(2);
		EmitMove(RegisterOperand(UsilOperandType.TempRegister, packed.RegisterIndex, [0]), address.Element!);
		EmitMove(RegisterOperand(UsilOperandType.TempRegister, packed.RegisterIndex, [1]), address.ByteOffset);
		return (view, Copy(packed));
	}
}
