using AssetRipper.ShaderDecompiler.Dxil.Llvm;
using AssetRipper.ShaderDecompiler.Usil;
using System.Globalization;

namespace AssetRipper.ShaderDecompiler.Dxil;

/// <summary>
/// The memory operations of compute programs: thread group shared memory, its atomic operations, stores to raw and
/// structured views and structured buffer counters.
/// </summary>
/// <remarks>
/// <para>
/// The operations take the representation the DXBC converter gives them, so that the HLSL writer writes both the same way.
/// A <c>groupshared</c> variable is an LLVM global in address space 3, which DXC flattens to a one-dimensional array of
/// scalars. It becomes thread group memory of single dword elements (<see cref="UsilThreadGroupMemory.IsDwordArray"/>):
/// loads and stores address the scalar index as the element, and <c>atomicrmw</c> and <c>cmpxchg</c> on it become
/// <see cref="UsilInstructionType.AtomicOperation"/>. The dwords hold the bits of the original scalars, so floats pass
/// through them unchanged.
/// </para>
/// <para>
/// <c>bufferStore</c> and <c>rawBufferStore</c> on a byte address view become <see cref="UsilInstructionType.StoreRaw"/>
/// at the byte address, and on a structured view <see cref="UsilInstructionType.StoreStructured"/> at the element and byte
/// offset; the write mask selects the dwords, as the mask of a DXBC store does.
/// </para>
/// </remarks>
internal sealed partial class DxilToUsil
{
	/// <summary>
	/// The address space of thread group shared memory.
	/// </summary>
	private const int GroupSharedAddressSpace = 3;

	/// <summary>
	/// The most dwords of thread group memory: Direct3D allows 32 KB per thread group.
	/// </summary>
	internal const long MaxGroupSharedScalars = 8192;

	/// <summary>
	/// The thread group memory register of each groupshared variable.
	/// </summary>
	private readonly Dictionary<LlvmGlobalVariable, int> groupMemory = [];

	/// <summary>
	/// The thread group memory registers whose signed and unsigned minimum or maximum atomics were converted.
	/// </summary>
	private readonly HashSet<int> signedGroupAtomics = [];

	private readonly HashSet<int> unsignedGroupAtomics = [];

	/// <summary>
	/// The atomicrmw operation codes of the bitcode format.
	/// </summary>
	private enum AtomicRmwOperation
	{
		Exchange = 0,
		Add = 1,
		Subtract = 2,
		And = 3,
		Nand = 4,
		Or = 5,
		Xor = 6,
		Max = 7,
		Min = 8,
		UnsignedMax = 9,
		UnsignedMin = 10,
	}

	/// <summary>
	/// A pointer to one scalar of thread group shared memory.
	/// </summary>
	/// <param name="register">The thread group memory register.</param>
	/// <param name="index">The constant part of the scalar index.</param>
	/// <param name="relative">The dynamic part of the scalar index, or null.</param>
	private sealed class DxilGroupPointerSlot(int register, int index, UsilOperand? relative) : DxilValueSlot
	{
		public int Register { get; } = register;

		public int Index { get; } = index;

		public UsilOperand? Relative { get; } = relative;
	}

	/// <summary>
	/// The pointer into thread group memory that <paramref name="pointer"/> is, or null when it points elsewhere.
	/// </summary>
	private DxilGroupPointerSlot? GetGroupPointer(LlvmValue pointer)
	{
		switch (pointer)
		{
			case LlvmInstruction when slots.GetValueOrDefault(pointer) is DxilGroupPointerSlot slot:
				return slot;
			case LlvmGlobalVariable { AddressSpace: GroupSharedAddressSpace } global:
				return DeclareGroupMemory(global, out _) is { } globalRegister ? new DxilGroupPointerSlot(globalRegister, 0, null) : null;
			case LlvmConstant { Kind: LlvmConstantKind.ElementPointer } expression when expression.Elements.Length > 0
				&& expression.Elements[0] is LlvmGlobalVariable { AddressSpace: GroupSharedAddressSpace } baseGlobal:
				{
					if (DeclareGroupMemory(baseGlobal, out LlvmType type) is not { } register)
					{
						return null;
					}
					return OffsetGroupPointer(new DxilGroupPointerSlot(register, 0, null), type, expression.Elements.AsSpan(1));
				}
			default:
				return null;
		}
	}

	/// <summary>
	/// The thread group memory register of a groupshared variable, declared on first use; null when its type is not an array
	/// of 32-bit scalars of at most <see cref="MaxGroupSharedScalars"/> elements.
	/// </summary>
	private int? DeclareGroupMemory(LlvmGlobalVariable global, out LlvmType type)
	{
		type = global.ValueType;
		if (groupMemory.TryGetValue(global, out int existing))
		{
			return existing;
		}
		long count = GetScalarCount(type, MaxGroupSharedScalars);
		LlvmType scalar = type;
		while (scalar.Kind == LlvmTypeKind.Array && scalar.ElementType is { } element)
		{
			scalar = element;
		}
		bool dword = scalar.Kind == LlvmTypeKind.Float || (scalar.IsInteger && scalar.Width == 32);
		if (count is <= 0 or > MaxGroupSharedScalars || !dword)
		{
			return null;
		}
		int register = groupMemory.Count;
		groupMemory.Add(global, register);
		Shader.ThreadGroupMemory[register] = new UsilThreadGroupMemory(register, 4, (int)count, false);
		return register;
	}

	/// <summary>
	/// Applies getelementptr indices to a thread group memory pointer, as <see cref="Offset"/> does for local arrays.
	/// </summary>
	private DxilGroupPointerSlot? OffsetGroupPointer(DxilGroupPointerSlot root, LlvmType type, ReadOnlySpan<LlvmValue> indices)
	{
		int constant = root.Index;
		UsilOperand? relative = root.Relative;
		LlvmType current = type;
		for (int i = 0; i < indices.Length; i++)
		{
			if (i > 0)
			{
				if (current.Kind != LlvmTypeKind.Array || current.ElementType is null)
				{
					return null;
				}
				current = current.ElementType;
			}
			long stride = GetScalarCount(current, MaxGroupSharedScalars);
			if (stride is <= 0 or > MaxGroupSharedScalars)
			{
				return null;
			}
			if (TryGetInteger(indices[i], out long index))
			{
				long offset = index * stride;
				if (offset is < -MaxGroupSharedScalars or > MaxGroupSharedScalars)
				{
					return null;
				}
				constant = checked(constant + (int)offset);
				continue;
			}
			UsilOperand dynamic = Read(indices[i]);
			if (stride != 1)
			{
				UsilOperand scaled = AllocateLane();
				Emit(UsilInstructionType.Multiply, scaled, dynamic, new UsilOperand((int)stride)).IsIntVariant = true;
				dynamic = new UsilOperand(scaled);
			}
			if (relative is not null)
			{
				UsilOperand sum = AllocateLane();
				Emit(UsilInstructionType.Add, sum, relative, dynamic).IsIntVariant = true;
				dynamic = new UsilOperand(sum);
			}
			relative = dynamic;
		}
		return new DxilGroupPointerSlot(root.Register, constant, relative);
	}

	/// <summary>
	/// Converts a getelementptr into thread group memory; returns false for other pointers.
	/// </summary>
	private bool TryConvertGroupElementPointer(LlvmInstruction instruction)
	{
		if (GetGroupPointer(instruction.Operands[0]) is not { } root)
		{
			return false;
		}
		DxilGroupPointerSlot? result = instruction.ExplicitType is { } type ? OffsetGroupPointer(root, type, instruction.Operands.AsSpan(1)) : null;
		if (result is null)
		{
			Unsupported(instruction, "getelementptr into thread group memory with these indices");
			return true;
		}
		slots[instruction] = result;
		return true;
	}

	/// <summary>
	/// Converts a load or store of thread group memory; returns false for other pointers.
	/// </summary>
	private bool TryConvertGroupMemoryAccess(LlvmInstruction instruction)
	{
		if (GetGroupPointer(instruction.Operands[0]) is not { } pointer)
		{
			return false;
		}
		LlvmType valueType = instruction.Opcode == LlvmOpcode.Load ? instruction.Type : instruction.Operands[1].Type;
		if (!(valueType.Kind == LlvmTypeKind.Float || (valueType.IsInteger && valueType.Width == 32)))
		{
			Unsupported(instruction, $"{instruction.Opcode.ToString().ToLowerInvariant()} of {valueType} in thread group memory");
			return true;
		}
		UsilOperand memory = GroupMemoryOperand(pointer.Register);
		if (instruction.Opcode == LlvmOpcode.Load)
		{
			// Source order: element index, byte offset, memory.
			Define(instruction, UsilInstructionType.LoadResourceStructured, GroupElementIndex(pointer), new UsilOperand(0), memory);
		}
		else
		{
			// Source order: memory, element index, byte offset, value.
			UsilInstruction store = new();
			store.InstructionType = UsilInstructionType.StoreStructured;
			store.SrcOperands.Add(memory);
			store.SrcOperands.Add(GroupElementIndex(pointer));
			store.SrcOperands.Add(new UsilOperand(0));
			store.SrcOperands.Add(Read(instruction.Operands[1]));
			output.Add(store);
		}
		return true;
	}

	/// <summary>
	/// Converts atomicrmw and cmpxchg on thread group memory.
	/// </summary>
	/// <remarks>
	/// HLSL's Interlocked functions on groupshared variables compile to these LLVM instructions. The result is the value the
	/// memory held before; a cmpxchg also returns whether it was replaced, which is computed from the original value when
	/// the program reads it.
	/// </remarks>
	private void ConvertGroupAtomic(LlvmInstruction instruction)
	{
		if (GetGroupPointer(instruction.Operands[0]) is not { } pointer)
		{
			Unsupported(instruction, $"{instruction.Opcode} outside thread group memory");
			return;
		}
		bool exchange = instruction.Opcode == LlvmOpcode.CompareExchange;
		LlvmType valueType = instruction.Operands[1].Type;
		if (!valueType.IsInteger || valueType.Width != 32)
		{
			Unsupported(instruction, $"{instruction.Opcode} on {valueType} in thread group memory");
			return;
		}
		bool used = users.ContainsKey(instruction);
		UsilAtomicOperation operation;
		if (exchange)
		{
			operation = used ? UsilAtomicOperation.CompareExchange : UsilAtomicOperation.CompareStore;
		}
		else
		{
			UsilAtomicOperation? converted = (AtomicRmwOperation)instruction.SubOpcode switch
			{
				AtomicRmwOperation.Exchange => UsilAtomicOperation.Exchange,
				AtomicRmwOperation.Add => UsilAtomicOperation.Add,
				AtomicRmwOperation.And => UsilAtomicOperation.And,
				AtomicRmwOperation.Or => UsilAtomicOperation.Or,
				AtomicRmwOperation.Xor => UsilAtomicOperation.Xor,
				AtomicRmwOperation.Max => UsilAtomicOperation.MaxSigned,
				AtomicRmwOperation.Min => UsilAtomicOperation.MinSigned,
				AtomicRmwOperation.UnsignedMax => UsilAtomicOperation.MaxUnsigned,
				AtomicRmwOperation.UnsignedMin => UsilAtomicOperation.MinUnsigned,
				_ => null,
			};
			if (converted is null)
			{
				Unsupported(instruction, $"atomicrmw {(AtomicRmwOperation)instruction.SubOpcode} in thread group memory");
				return;
			}
			operation = converted.Value;
		}

		UsilInstruction atomic = new();
		atomic.InstructionType = UsilInstructionType.AtomicOperation;
		atomic.SrcOperands.Add(GroupMemoryOperand(pointer.Register));
		atomic.SrcOperands.Add(GroupAddress(pointer));
		atomic.SrcOperands.Add(Read(instruction.Operands[1]));
		if (exchange)
		{
			atomic.SrcOperands.Add(Read(instruction.Operands[2]));
		}
		atomic.SrcOperands.Add(new UsilOperand((int)operation));

		// InterlockedExchange and InterlockedCompareExchange always pass the original value out; the other functions when it is read.
		bool hasResult = used || operation is UsilAtomicOperation.Exchange or UsilAtomicOperation.CompareExchange;
		if (exchange && hasResult)
		{
			// { original value, replaced }: component 0 and 1 of one register.
			int register = AllocateRegister();
			atomic.DestOperand = Temp(register, [0]);
			output.Add(atomic);
			slots[instruction] = new DxilVectorSlot(register);
			if (users.GetValueOrDefault(instruction)?.Any(u => u.Opcode == LlvmOpcode.ExtractValue && u.Indices.Length == 1 && u.Indices[0] == 1) == true)
			{
				Emit(UsilInstructionType.Equal, Temp(register, [1]), Temp(register, [0]), Read(instruction.Operands[1])).IsIntVariant = true;
			}
		}
		else if (hasResult)
		{
			UsilOperand destination = AllocateLane();
			atomic.DestOperand = new UsilOperand(destination);
			output.Add(atomic);
			slots[instruction] = new DxilOperandSlot(destination);
		}
		else
		{
			output.Add(atomic);
		}

		if (operation is UsilAtomicOperation.MaxSigned or UsilAtomicOperation.MinSigned)
		{
			signedGroupAtomics.Add(pointer.Register);
			UsilThreadGroupMemory memory = Shader.ThreadGroupMemory[pointer.Register];
			Shader.ThreadGroupMemory[pointer.Register] = memory with { SignedElements = true };
		}
		else if (operation is UsilAtomicOperation.MaxUnsigned or UsilAtomicOperation.MinUnsigned)
		{
			unsignedGroupAtomics.Add(pointer.Register);
		}
	}

	/// <summary>
	/// Reports thread group memory that both signed and unsigned minimum or maximum atomics change.
	/// </summary>
	/// <remarks>
	/// HLSL compares by the type of the variable, so one declaration cannot express both; the memory is declared as
	/// <c>int</c> for the signed ones, and the unsigned ones are listed as unsupported.
	/// </remarks>
	private void CheckGroupAtomicSignedness()
	{
		foreach (int register in signedGroupAtomics.Intersect(unsignedGroupAtomics).Order())
		{
			string text = string.Create(CultureInfo.InvariantCulture,
				$"unsigned atomic minimum or maximum on {UsilThreadGroupMemory.GetName(register)}, which signed atomics also change; it is declared int, so they compare signed");
			Shader.UnsupportedInstructions.Add(text);
			UsilInstruction comment = new();
			comment.InstructionType = UsilInstructionType.Comment;
			UsilOperand commentOperand = new();
			commentOperand.OperandType = UsilOperandType.Comment;
			commentOperand.Comment = $" ERROR: not decompiled exactly: {text}";
			comment.DestOperand = commentOperand;
			Shader.Instructions.Insert(0, comment);
		}
	}

	private static UsilOperand GroupMemoryOperand(int register)
	{
		UsilOperand operand = new();
		operand.OperandType = UsilOperandType.ThreadGroupMemory;
		operand.RegisterIndex = register;
		operand.MetadataName = UsilThreadGroupMemory.GetName(register);
		operand.MetadataNameAssigned = true;
		operand.ValueKind = UsilValueKind.UInt;
		operand.Mask = [0];
		return operand;
	}

	/// <summary>
	/// The element index of a thread group memory pointer: its constant, its dynamic part, or their sum.
	/// </summary>
	private UsilOperand GroupElementIndex(DxilGroupPointerSlot pointer)
	{
		if (pointer.Relative is null)
		{
			return new UsilOperand(pointer.Index);
		}
		if (pointer.Index == 0)
		{
			return new UsilOperand(pointer.Relative);
		}
		UsilOperand sum = AllocateLane();
		Emit(UsilInstructionType.Add, sum, new UsilOperand(pointer.Relative), new UsilOperand(pointer.Index)).IsIntVariant = true;
		return new UsilOperand(sum);
	}

	/// <summary>
	/// The address of an atomic operation on thread group memory: the element index and the byte offset 0, in two components.
	/// </summary>
	private UsilOperand GroupAddress(DxilGroupPointerSlot pointer)
	{
		UsilOperand index = GroupElementIndex(pointer);
		if (index.IsImmediate)
		{
			UsilOperand address = new();
			address.OperandType = UsilOperandType.ImmediateInt;
			address.ImmInt = [index.ImmInt[0], 0];
			address.Mask = [0, 1];
			address.ValueKind = UsilValueKind.Int;
			return address;
		}
		int register = AllocateRegister();
		Emit(UsilInstructionType.Move, Temp(register, [0]), index);
		Emit(UsilInstructionType.Move, Temp(register, [1]), new UsilOperand(0));
		return Temp(register, [0, 1]);
	}

	/// <summary>
	/// Converts a bufferStore or rawBufferStore to a byte address or structured view.
	/// </summary>
	private void RawOrStructuredStore(LlvmInstruction instruction, ReadOnlySpan<LlvmValue> arguments, DxilHandleSlot view)
	{
		// bufferStore(view, index, offset, v0, v1, v2, v3, mask); rawBufferStore adds the alignment.
		if (arguments.Length < 9 || !TryGetInteger(arguments[8], out long writeMask) || (writeMask & ~0xF) != 0)
		{
			Unsupported(instruction, "store to a raw or structured buffer with a dynamic write mask");
			return;
		}
		List<int> components = [];
		for (int component = 0; component < 4; component++)
		{
			if ((writeMask & (1 << component)) != 0)
			{
				components.Add(component);
			}
		}
		if (components.Count == 0)
		{
			return;
		}
		LlvmValue[] values = new LlvmValue[components.Count];
		for (int i = 0; i < components.Count; i++)
		{
			values[i] = arguments[4 + components[i]];
		}
		if (values.Any(v => !(v.Type.Kind == LlvmTypeKind.Float || (v.Type.IsInteger && v.Type.Width == 32))))
		{
			Unsupported(instruction, $"store of {values[0].Type} to a raw or structured buffer");
			return;
		}
		bool structured = view.Resource?.Kind == DxilResourceKind.StructuredBuffer;
		UsilInstruction store = new();
		store.InstructionType = structured ? UsilInstructionType.StoreStructured : UsilInstructionType.StoreRaw;
		store.SrcOperands.Add(ResourceOperand(UsilOperandType.UavRegister, view.Register, [.. components]));
		store.SrcOperands.Add(Read(arguments[2]));
		if (structured)
		{
			store.SrcOperands.Add(Read(arguments[3]));
		}
		store.SrcOperands.Add(Compose(values));
		output.Add(store);
	}

	private bool UpdateCounter(LlvmInstruction instruction, ReadOnlySpan<LlvmValue> arguments)
	{
		// bufferUpdateCounter(view, increment): IncrementCounter returns the count before, DecrementCounter the count after.
		if (GetHandle(arguments[1], DxilResourceClass.UnorderedAccess) is not { Resource.Kind: DxilResourceKind.StructuredBuffer } view
			|| !TryGetInteger(arguments[2], out long increment) || increment == 0)
		{
			return false;
		}
		string typeName = view.Resource?.TypeName ?? string.Empty;
		if (typeName.Contains("AppendStructuredBuffer", StringComparison.Ordinal) || typeName.Contains("ConsumeStructuredBuffer", StringComparison.Ordinal))
		{
			// Append and Consume address no element; the stores and loads of the counter's index would have to be grouped
			// into the call, as the DXBC converter does.
			Unsupported(instruction, "the counter of an append or consume buffer");
			return true;
		}
		UsilInstructionType type = increment > 0 ? UsilInstructionType.IncrementCounter : UsilInstructionType.DecrementCounter;
		UsilInstruction counter = Define(instruction, type, ResourceOperand(UsilOperandType.UavRegister, view.Register, [0]));
		counter.IsIntUnsigned = true;
		if (Shader.Uavs.TryGetValue(view.Register, out UsilResource? resource))
		{
			Shader.Uavs[view.Register] = resource with { HasCounter = true };
		}
		return true;
	}
}
