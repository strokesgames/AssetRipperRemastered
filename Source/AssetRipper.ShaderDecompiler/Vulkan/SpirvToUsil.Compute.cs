using AssetRipper.ShaderDecompiler.Usil;
using System.Globalization;
using System.Text.RegularExpressions;

namespace AssetRipper.ShaderDecompiler.Vulkan;

/// <summary>
/// The conversion of compute entry points: the thread IDs, the thread group size, workgroup variables, barriers and the
/// counters of append, consume and counter buffers.
/// </summary>
/// <remarks>
/// <para>
/// Unity's Vulkan compute kernels come from HLSLcc, which translates the DXBC program of the kernel through GLSL, or from DXC.
/// HLSLcc keeps the DXBC shapes: thread group memory is <c>TGSM&lt;n&gt;</c>, an array of structs holding one array of words for
/// structured memory and an array of words for raw memory, and a barrier is <c>memoryBarrierShared()</c> and
/// <c>memoryBarrier()</c> followed by <c>barrier()</c>. Workgroup variables become thread group memory in the same layout, so
/// the HLSL writer writes them the way it writes DXBC programs, and the barriers of one DXBC <c>sync</c> become one barrier
/// again. DXC keeps the element types of its workgroup arrays; arrays of 32-bit scalars and vectors are supported.
/// </para>
/// <para>
/// The hidden counter of an append, consume or counter buffer is a storage buffer of its own on Vulkan: HLSLcc names it after
/// the buffer with <c>_counterBuf</c> appended, DXC <c>counter.var.</c> followed by the buffer's name. Adding 1 to it becomes
/// <c>IncrementCounter</c> and adding -1 <c>DecrementCounter</c>, whose result is the new count, so the original count it
/// replaces is that plus 1. <see cref="UsilCounterBufferResolver"/> turns them into Append and Consume where the program uses
/// the buffer as one.
/// </para>
/// </remarks>
internal sealed partial class SpirvToUsil
{
	/// <summary>
	/// The execution mode that sets the workgroup size from literals.
	/// </summary>
	private const uint LocalSizeMode = 17;

	/// <summary>
	/// The execution mode that sets the workgroup size from constant ids.
	/// </summary>
	private const uint LocalSizeIdMode = 38;

	/// <summary>
	/// The suffix HLSLcc gives the counter buffer of a structured buffer.
	/// </summary>
	private const string HlslccCounterSuffix = "_counterBuf";

	/// <summary>
	/// The prefix DXC gives the counter variable of a structured buffer.
	/// </summary>
	private const string DxcCounterPrefix = "counter.var.";

	/// <summary>
	/// The memory semantics bit of workgroup memory.
	/// </summary>
	private const uint WorkgroupMemorySemantics = 0x100;

	/// <summary>
	/// The memory semantics bits of uniform, cross-workgroup, atomic counter and image memory, which Direct3D has in views.
	/// </summary>
	private const uint ViewMemorySemantics = 0x40 | 0x200 | 0x400 | 0x800;

	/// <summary>
	/// The DXBC sync flags the HLSL writer turns into a barrier function, see <see cref="UsilInstructionType.Barrier"/>.
	/// </summary>
	private const int SyncThreadsInGroup = 1;
	private const int SyncGroupMemory = 2;
	private const int SyncViewMemoryInGroup = 4;
	private const int SyncViewMemory = 8;

	/// <summary>
	/// The scope of a workgroup.
	/// </summary>
	private const uint WorkgroupScope = 2;

	private readonly Dictionary<uint, GroupLayout> groupLayouts = [];
	private readonly Dictionary<uint, uint> counterTargets = [];
	private int nextGroupRegister;
	private int pendingBarrierFlags;

	/// <summary>
	/// How a workgroup variable is laid out in thread group memory.
	/// </summary>
	private enum GroupShape
	{
		/// <summary>One 32-bit scalar: raw memory of one dword.</summary>
		Scalar,
		/// <summary>An array of 32-bit words read by word index: raw memory (HLSLcc's raw thread group memory).</summary>
		Words,
		/// <summary>An array of structs holding one array of words: structured memory (HLSLcc's structured thread group memory).</summary>
		WordStructs,
		/// <summary>An array of 32-bit scalars or vectors: structured memory with one element per entry (DXC).</summary>
		Elements,
	}

	/// <summary>
	/// The layout of a workgroup variable.
	/// </summary>
	/// <param name="Shape">The shape.</param>
	/// <param name="Count">The number of elements, or of words of raw memory.</param>
	/// <param name="Stride">The bytes per element of structured memory.</param>
	private sealed record class GroupLayout(GroupShape Shape, int Count, int Stride)
	{
		public bool IsRaw => Shape is GroupShape.Scalar or GroupShape.Words;
	}

	/// <summary>
	/// The thread ID built-ins of compute entry points, read as the compute shader inputs of Direct3D.
	/// </summary>
	/// <returns>The variable, or null when the built-in is not one of them.</returns>
	private Variable? DeclareComputeInput(SpirvBuiltIn builtIn, SpirvType type)
	{
		if (entryPoint.Model != SpirvExecutionModel.GLCompute)
		{
			return null;
		}
		UsilOperandType? operand = builtIn switch
		{
			SpirvBuiltIn.GlobalInvocationId => UsilOperandType.InputThreadID,
			SpirvBuiltIn.WorkgroupId => UsilOperandType.InputThreadGroupID,
			SpirvBuiltIn.LocalInvocationId => UsilOperandType.InputThreadIDInGroup,
			SpirvBuiltIn.LocalInvocationIndex => UsilOperandType.InputThreadIDInGroupFlattened,
			_ => null,
		};
		return operand is { } operandType ? Variable.SpecialInput(operandType, type, builtIn, UsilValueKind.UInt) : null;
	}

	/// <summary>
	/// Sets the thread group size of a compute entry point from its LocalSize or LocalSizeId execution mode.
	/// </summary>
	private void ApplyThreadGroupSize()
	{
		if (entryPoint.Model != SpirvExecutionModel.GLCompute)
		{
			return;
		}
		NeedsShaderModel5 = true;
		foreach (SpirvInstruction mode in module.ExecutionModes)
		{
			if (mode.OperandCount < 5 || mode[0] != entryPoint.Function)
			{
				continue;
			}
			if (mode[1] == LocalSizeMode)
			{
				Program.ThreadGroupSize = [checked((int)mode[2]), checked((int)mode[3]), checked((int)mode[4])];
			}
			else if (mode[1] == LocalSizeIdMode && module.TryGetConstantValue(mode[2], out uint x) && module.TryGetConstantValue(mode[3], out uint y) && module.TryGetConstantValue(mode[4], out uint z))
			{
				Program.ThreadGroupSize = [checked((int)x), checked((int)y), checked((int)z)];
			}
		}
	}

	/// <summary>
	/// Declares a workgroup variable as thread group memory, in the register of HLSLcc's <c>TGSM&lt;n&gt;</c> name when it has one.
	/// </summary>
	private Variable DeclareGroupShared(uint id, SpirvType type)
	{
		if (entryPoint.Model != SpirvExecutionModel.GLCompute || GetGroupLayout(type) is not { } layout)
		{
			Notes.Add($"Workgroup variable %{id} ({type.Kind}) has a layout that is not supported.");
			return Variable.Unsupported(type);
		}
		int register = GetGroupRegister(id);
		Program.ThreadGroupMemory[register] = layout.IsRaw
			? new UsilThreadGroupMemory(register, 4, layout.Count, true)
			: new UsilThreadGroupMemory(register, layout.Stride, layout.Count, false);
		groupLayouts[id] = layout;
		NeedsShaderModel5 = true;
		return Variable.GroupShared(register, type);
	}

	private GroupLayout? GetGroupLayout(SpirvType type)
	{
		if (IsWord(type))
		{
			return new GroupLayout(GroupShape.Scalar, 1, 4);
		}
		if (type.Kind != SpirvTypeKind.Array || type.Count <= 0)
		{
			return null;
		}
		SpirvType element = module.GetType(type.ElementType);
		if (IsWord(element))
		{
			// HLSLcc declares raw memory as words; DXC declares an array of scalars, which is structured memory.
			return IsDxcModule ? new GroupLayout(GroupShape.Elements, type.Count, 4) : new GroupLayout(GroupShape.Words, type.Count, 4);
		}
		if (element.Kind == SpirvTypeKind.Vector && IsWord(module.GetType(element.ElementType)))
		{
			return new GroupLayout(GroupShape.Elements, type.Count, checked(4 * element.Count));
		}
		if (element.Kind == SpirvTypeKind.Struct && element.Members.Length == 1 && module.GetType(element.Members[0]) is { Kind: SpirvTypeKind.Array, Count: > 0 } words
			&& IsWord(module.GetType(words.ElementType)))
		{
			return new GroupLayout(GroupShape.WordStructs, type.Count, checked(4 * words.Count));
		}
		return null;
	}

	/// <summary>
	/// Whether a type is a 32-bit integer or float.
	/// </summary>
	private static bool IsWord(SpirvType type)
	{
		return type.Kind is SpirvTypeKind.Int or SpirvTypeKind.Float && type.Width == 32;
	}

	/// <summary>
	/// The register of a workgroup variable: the number of HLSLcc's <c>TGSM&lt;n&gt;</c> name, or the next free one.
	/// </summary>
	private int GetGroupRegister(uint id)
	{
		Match match = GroupMemoryName().Match(module.GetName(id) ?? string.Empty);
		if (match.Success && int.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int named) && !Program.ThreadGroupMemory.ContainsKey(named))
		{
			return named;
		}
		while (Program.ThreadGroupMemory.ContainsKey(nextGroupRegister) || IsNamedGroupRegister(nextGroupRegister))
		{
			nextGroupRegister++;
		}
		return nextGroupRegister++;
	}

	/// <summary>
	/// Whether another workgroup variable is named after <paramref name="register"/>, so that it keeps that register.
	/// </summary>
	private bool IsNamedGroupRegister(int register)
	{
		string name = string.Create(CultureInfo.InvariantCulture, $"TGSM{register}");
		return module.GlobalVariables.Any(v => (SpirvStorageClass)v[2] == SpirvStorageClass.Workgroup && string.Equals(module.GetName(v[1]), name, StringComparison.Ordinal));
	}

	/// <summary>
	/// The place an access chain into thread group memory points to.
	/// </summary>
	/// <param name="layout">The variable's layout.</param>
	/// <param name="type">The variable's type.</param>
	/// <param name="path">The access chain.</param>
	/// <param name="element">The element index of structured memory, or null for raw memory.</param>
	/// <param name="byteOffset">The byte offset in the element, or the byte address in raw memory.</param>
	/// <param name="count">The number of words.</param>
	/// <returns>Whether the chain can be represented.</returns>
	private bool TryGetGroupAddress(GroupLayout layout, SpirvType type, AccessPath path, out UsilOperand? element, out UsilOperand byteOffset, out int count)
	{
		element = null;
		byteOffset = IntImmediate(0, 1, UsilValueKind.UInt);
		count = 1;
		PathIndex[] indices = path.Indices;
		switch (layout.Shape)
		{
			case GroupShape.Scalar:
				return indices.Length == 0;
			case GroupShape.Words:
				if (indices.Length != 1)
				{
					return false;
				}
				byteOffset = WordToByteOffset(indices[0], 0);
				return true;
			case GroupShape.WordStructs:
				if (indices.Length != 3 || !indices[1].IsConstant || indices[1].Constant != 0)
				{
					return false;
				}
				element = IndexOperand(indices[0]);
				byteOffset = WordToByteOffset(indices[2], 0);
				return true;
			case GroupShape.Elements:
				{
					SpirvType entry = module.GetType(type.ElementType);
					if (indices.Length == 1)
					{
						element = IndexOperand(indices[0]);
						count = Math.Max(GetComponentCount(entry), 1);
						return true;
					}
					if (indices.Length == 2 && entry.Kind == SpirvTypeKind.Vector && indices[1].IsConstant && indices[1].Constant < (uint)entry.Count)
					{
						element = IndexOperand(indices[0]);
						byteOffset = IntImmediate(checked((int)indices[1].Constant * 4), 1, UsilValueKind.UInt);
						return true;
					}
					return false;
				}
			default:
				return false;
		}
	}

	/// <summary>
	/// Loads a scalar or vector of words from thread group memory.
	/// </summary>
	private bool TryLoadGroupShared(Variable variable, AccessPath path, SpirvInstruction instruction)
	{
		int resultCount = GetComponentCount(GetResultType(instruction));
		if (!groupLayouts.TryGetValue(path.Root, out GroupLayout? layout) || resultCount == 0
			|| !TryGetGroupAddress(layout, variable.Type, path, out UsilOperand? element, out UsilOperand byteOffset, out int count) || count != resultCount)
		{
			return false;
		}
		UsilOperand dest = DefineResult(instruction);
		UsilOperand memory = GroupMemoryOperand(variable.Register, Lanes(count));
		if (element is null)
		{
			Emit(UsilInstructionType.LoadResourceRaw, dest, byteOffset, memory);
		}
		else
		{
			Emit(UsilInstructionType.LoadResourceStructured, dest, element, byteOffset, memory);
		}
		return true;
	}

	/// <summary>
	/// Stores a scalar or vector of words to thread group memory.
	/// </summary>
	private bool TryStoreGroupShared(Variable variable, AccessPath path, SpirvValue value)
	{
		if (value.Operand is null || !groupLayouts.TryGetValue(path.Root, out GroupLayout? layout)
			|| !TryGetGroupAddress(layout, variable.Type, path, out UsilOperand? element, out UsilOperand byteOffset, out int count))
		{
			return false;
		}
		UsilOperand memory = GroupMemoryOperand(variable.Register, Lanes(count));
		UsilOperand stored = Resize(value.Operand, count);
		if (element is null)
		{
			Emit(UsilInstructionType.StoreRaw, null, memory, byteOffset, stored);
		}
		else
		{
			Emit(UsilInstructionType.StoreStructured, null, memory, element, byteOffset, stored);
		}
		return true;
	}

	/// <summary>
	/// Converts an atomic operation of a compute program on thread group memory or on the counter of a structured buffer.
	/// </summary>
	/// <returns>Whether the operation was converted; false leaves it to the other atomic conversions.</returns>
	private bool TryConvertComputeAtomic(SpirvInstruction instruction)
	{
		if (entryPoint.Model != SpirvExecutionModel.GLCompute)
		{
			return false;
		}
		uint pointer = instruction.Op == SpirvOp.AtomicStore ? instruction[0] : instruction[2];
		if (!paths.ContainsKey(pointer) && !variables.ContainsKey(pointer))
		{
			return false;
		}
		AccessPath path = ResolvePointer(pointer);
		if (counterTargets.TryGetValue(path.Root, out uint target))
		{
			return TryConvertCounterAtomic(instruction, target);
		}
		return variables[path.Root] is { Kind: VariableKind.GroupShared } memory && TryConvertGroupSharedAtomic(instruction, memory, path);
	}

	/// <summary>
	/// Converts an atomic operation on a word of thread group memory to the DXBC form of the HLSL writer.
	/// </summary>
	private bool TryConvertGroupSharedAtomic(SpirvInstruction instruction, Variable memory, AccessPath path)
	{
		bool hasResult = instruction.Op != SpirvOp.AtomicStore;
		UsilValueKind kind = hasResult ? GetKind(GetResultType(instruction)) : GetValue(instruction[3]).Kind;
		if (kind == UsilValueKind.Float && instruction.Op is not (SpirvOp.AtomicExchange or SpirvOp.AtomicLoad or SpirvOp.AtomicStore))
		{
			return false;
		}
		if (!groupLayouts.TryGetValue(path.Root, out GroupLayout? layout)
			|| !TryGetGroupAddress(layout, memory.Type, path, out UsilOperand? element, out UsilOperand byteOffset, out int count) || count != 1)
		{
			return false;
		}
		UsilValueKind valueKind = kind == UsilValueKind.Float ? UsilValueKind.UInt : kind;
		bool used = hasResult && IsUsed(instruction[1]);
		(UsilAtomicOperation Operation, UsilOperand[] Values)? call = instruction.Op switch
		{
			SpirvOp.AtomicIAdd => (UsilAtomicOperation.Add, [Read(instruction[5], 1)]),
			SpirvOp.AtomicISub => (UsilAtomicOperation.Add, [Negate(Read(instruction[5], 1))]),
			SpirvOp.AtomicIIncrement => (UsilAtomicOperation.Add, [IntImmediate(1, 1, valueKind)]),
			SpirvOp.AtomicIDecrement => (UsilAtomicOperation.Add, [IntImmediate(-1, 1, valueKind)]),
			SpirvOp.AtomicSMin => (UsilAtomicOperation.MinSigned, [Read(instruction[5], 1)]),
			SpirvOp.AtomicUMin => (UsilAtomicOperation.MinUnsigned, [Read(instruction[5], 1)]),
			SpirvOp.AtomicSMax => (UsilAtomicOperation.MaxSigned, [Read(instruction[5], 1)]),
			SpirvOp.AtomicUMax => (UsilAtomicOperation.MaxUnsigned, [Read(instruction[5], 1)]),
			SpirvOp.AtomicAnd => (UsilAtomicOperation.And, [Read(instruction[5], 1)]),
			SpirvOp.AtomicOr => (UsilAtomicOperation.Or, [Read(instruction[5], 1)]),
			SpirvOp.AtomicXor => (UsilAtomicOperation.Xor, [Read(instruction[5], 1)]),
			SpirvOp.AtomicExchange => (UsilAtomicOperation.Exchange, [Read(instruction[5], 1)]),
			SpirvOp.AtomicCompareExchange or SpirvOp.AtomicCompareExchangeWeak when !used => (UsilAtomicOperation.CompareStore, [Read(instruction[7], 1), Read(instruction[6], 1)]),
			SpirvOp.AtomicCompareExchange or SpirvOp.AtomicCompareExchangeWeak => (UsilAtomicOperation.CompareExchange, [Read(instruction[7], 1), Read(instruction[6], 1)]),
			SpirvOp.AtomicLoad => (UsilAtomicOperation.Add, [IntImmediate(0, 1, valueKind)]),
			SpirvOp.AtomicStore => (UsilAtomicOperation.Exchange, [Read(instruction[3], 1)]),
			_ => null,
		};
		if (call is not { } operation)
		{
			return false;
		}
		// InterlockedExchange and InterlockedCompareExchange need their original value argument even when nothing reads it.
		bool needsOriginal = operation.Operation is UsilAtomicOperation.Exchange or UsilAtomicOperation.CompareExchange;
		UsilOperand? dest = used ? DefineResult(instruction) : needsOriginal ? NewTemporary(1) : null;
		if (hasResult && !used)
		{
			values[instruction[1]] = CreateZero(GetResultType(instruction));
		}
		UsilOperand target = GroupMemoryOperand(memory.Register, [0]);
		UsilOperand address = element is null ? byteOffset : PackAddress(element, byteOffset);
		Emit(UsilInstructionType.AtomicOperation, dest, [target, address, .. operation.Values, new UsilOperand((int)operation.Operation)]);
		if (operation.Operation is UsilAtomicOperation.MinSigned or UsilAtomicOperation.MaxSigned && Program.ThreadGroupMemory.TryGetValue(memory.Register, out UsilThreadGroupMemory? declared))
		{
			// InterlockedMin and InterlockedMax compare as the type of their destination.
			Program.ThreadGroupMemory[memory.Register] = declared with { SignedElements = true };
		}
		return true;
	}

	/// <summary>
	/// An operand of thread group memory register <paramref name="register"/>, named as the HLSL writer declares it.
	/// </summary>
	private static UsilOperand GroupMemoryOperand(int register, int[] mask)
	{
		UsilOperand operand = RegisterOperand(UsilOperandType.ThreadGroupMemory, register, mask);
		operand.MetadataName = UsilThreadGroupMemory.GetName(register);
		operand.MetadataNameAssigned = true;
		operand.ValueKind = UsilValueKind.UInt;
		return operand;
	}

	/// <summary>
	/// The element index and the byte offset of a structured access, in the two lanes the HLSL writer reads them from.
	/// </summary>
	private UsilOperand PackAddress(UsilOperand element, UsilOperand byteOffset)
	{
		if (element.OperandType == UsilOperandType.ImmediateInt && byteOffset.OperandType == UsilOperandType.ImmediateInt)
		{
			UsilOperand constant = IntImmediate(0, 2, UsilValueKind.UInt);
			constant.ImmInt = [element.ImmInt[0], byteOffset.ImmInt[0]];
			return constant;
		}
		UsilOperand packed = NewTemporary(2);
		EmitMove(RegisterOperand(UsilOperandType.TempRegister, packed.RegisterIndex, [0]), element);
		EmitMove(RegisterOperand(UsilOperandType.TempRegister, packed.RegisterIndex, [1]), byteOffset);
		return Copy(packed);
	}

	/// <summary>
	/// Declares the counter buffer of a structured buffer in a compute program, which only its atomic operations use.
	/// </summary>
	/// <returns>The variable, or null when the buffer is not a counter.</returns>
	private Variable? DeclareCounterBuffer(uint id, SpirvType type)
	{
		if (entryPoint.Model != SpirvExecutionModel.GLCompute || FindCountedBuffer(id, type) is not { } target)
		{
			return null;
		}
		counterTargets[id] = target;
		return Variable.Unsupported(type);
	}

	/// <summary>
	/// The storage buffer whose counter the buffer <paramref name="id"/> is, by HLSLcc's and DXC's names.
	/// </summary>
	private uint? FindCountedBuffer(uint id, SpirvType type)
	{
		string typeName = module.GetName(type.Id) ?? string.Empty;
		string variableName = module.GetName(id) ?? string.Empty;
		string? countedType = typeName.EndsWith(HlslccCounterSuffix, StringComparison.Ordinal) ? typeName[..^HlslccCounterSuffix.Length] : null;
		string? countedVariable = variableName.StartsWith(DxcCounterPrefix, StringComparison.Ordinal) ? variableName[DxcCounterPrefix.Length..] : null;
		if (countedType is null && countedVariable is null)
		{
			return null;
		}
		foreach (SpirvInstruction definition in module.GlobalVariables)
		{
			uint candidate = definition[1];
			if (candidate == id || (SpirvStorageClass)definition[2] is not (SpirvStorageClass.Uniform or SpirvStorageClass.StorageBuffer))
			{
				continue;
			}
			uint pointee = module.GetType(definition[0]).ElementType;
			if (countedType is not null && string.Equals(module.GetName(pointee), countedType, StringComparison.Ordinal)
				|| countedVariable is not null && string.Equals(module.GetName(candidate), countedVariable, StringComparison.Ordinal))
			{
				return candidate;
			}
		}
		return null;
	}

	/// <summary>
	/// Converts adding 1 or -1 to a buffer's counter to <c>IncrementCounter</c> or <c>DecrementCounter</c> of the buffer.
	/// </summary>
	/// <remarks>
	/// The atomic operation returns the count before the change. IncrementCounter returns it too; DecrementCounter returns the
	/// count after the change, so the original count is that plus 1.
	/// </remarks>
	private bool TryConvertCounterAtomic(SpirvInstruction instruction, uint target)
	{
		if (!variables.TryGetValue(target, out Variable? view) || view.Kind != VariableKind.StorageBuffer || !view.Writable)
		{
			return false;
		}
		int? delta = instruction.Op switch
		{
			SpirvOp.AtomicIIncrement => 1,
			SpirvOp.AtomicIDecrement => -1,
			SpirvOp.AtomicIAdd when module.TryGetConstantValue(instruction[5], out uint value) => unchecked((int)value),
			SpirvOp.AtomicISub when module.TryGetConstantValue(instruction[5], out uint value) => unchecked(-(int)value),
			_ => null,
		};
		if (delta is not (1 or -1))
		{
			return false;
		}
		bool used = IsUsed(instruction[1]);
		UsilOperand buffer = RegisterOperand(UsilOperandType.UavRegister, view.Register, [0]);
		if (delta == 1)
		{
			Emit(UsilInstructionType.IncrementCounter, used ? DefineResult(instruction) : null, buffer);
		}
		else if (!used)
		{
			Emit(UsilInstructionType.DecrementCounter, null, buffer);
		}
		else
		{
			UsilOperand count = NewTemporary(1);
			Emit(UsilInstructionType.DecrementCounter, count, buffer);
			EmitInteger(UsilInstructionType.Add, true, DefineResult(instruction), Copy(count), IntImmediate(1, 1, UsilValueKind.UInt));
		}
		if (!used)
		{
			values[instruction[1]] = CreateZero(GetResultType(instruction));
		}
		NeedsShaderModel5 = true;
		return true;
	}

	/// <summary>
	/// Converts the barriers of a compute program. The memory barriers that directly precede a barrier, or another memory
	/// barrier, are folded into it, because HLSLcc writes one DXBC <c>sync</c> as several GLSL barriers.
	/// </summary>
	/// <remarks>
	/// Workgroup memory is thread group memory and the other memory kinds are views. glslang's <c>memoryBarrier()</c>, which
	/// HLSLcc writes for a sync of views, also sets the workgroup memory bit, which HLSLcc does not mean, so in its modules a
	/// barrier with view memory does not count the workgroup bit. A control barrier waits for the group.
	/// </remarks>
	/// <returns>False when the memory semantics are not a constant.</returns>
	private bool TryConvertComputeBarrier(SpirvInstruction instruction, SpirvBlock block, int index)
	{
		bool control = instruction.Op == SpirvOp.ControlBarrier;
		uint scopeId = control ? instruction[1] : instruction[0];
		uint semanticsId = control ? instruction[2] : instruction[1];
		if (!module.TryGetConstantValue(semanticsId, out uint semantics) || !module.TryGetConstantValue(scopeId, out uint scope))
		{
			return false;
		}
		int flags = control ? SyncThreadsInGroup : 0;
		if ((semantics & ViewMemorySemantics) != 0)
		{
			flags |= scope == WorkgroupScope ? SyncViewMemoryInGroup : SyncViewMemory;
		}
		if ((semantics & WorkgroupMemorySemantics) != 0 && (IsDxcModule || (semantics & ViewMemorySemantics) == 0))
		{
			flags |= SyncGroupMemory;
		}
		flags |= pendingBarrierFlags;
		pendingBarrierFlags = 0;
		if (!control && index + 1 < block.Instructions.Count && block.Instructions[index + 1].Op is SpirvOp.MemoryBarrier or SpirvOp.ControlBarrier)
		{
			pendingBarrierFlags = flags;
			return true;
		}
		if (flags == 0)
		{
			return true;
		}
		Emit(UsilInstructionType.Barrier, null, new UsilOperand(flags));
		NeedsShaderModel5 = true;
		return true;
	}

	/// <summary>
	/// The byte address a word index of a byte address buffer in a compute program was computed from: HLSLcc reads the words of
	/// a DXBC raw access at byte address <c>a</c> as <c>buf[(a &gt;&gt; 2) + k]</c>, which is the word at <c>a + 4k</c>, since raw
	/// accesses ignore the two low bits of the address.
	/// </summary>
	/// <remarks>
	/// The accesses read <c>a</c> where they are, not where the shift read it, so the rebuilt address is only used while
	/// <c>a</c> still holds there, see <see cref="IsUnchangedAtWordAccesses"/>.
	/// </remarks>
	/// <returns>The byte address, or null when the index has another form or the program is not a compute program.</returns>
	private UsilOperand? TryGetRawByteAddress(PathIndex word)
	{
		if (entryPoint.Model != SpirvExecutionModel.GLCompute || word.IsConstant || !module.Definitions.TryGetValue(word.Id, out SpirvInstruction? definition))
		{
			return null;
		}
		long offset = 0;
		if (definition.Op == SpirvOp.IAdd && module.TryGetConstantValue(definition[3], out uint added) && module.Definitions.TryGetValue(definition[2], out SpirvInstruction? shifted))
		{
			offset = unchecked((int)added);
			definition = shifted;
		}
		if (definition.Op is not (SpirvOp.ShiftRightArithmetic or SpirvOp.ShiftRightLogical) || !module.TryGetConstantValue(definition[3], out uint shift) || shift != 2
			|| offset is < 0 or > 0xFFFF || !IsUnchangedAtWordAccesses(definition[2], definition[1], word.Id))
		{
			return null;
		}
		UsilOperand address = Read(definition[2], 1);
		if (offset == 0)
		{
			return address;
		}
		UsilOperand sum = NewTemporary(1);
		EmitInteger(UsilInstructionType.Add, true, sum, address, IntImmediate(checked((int)offset * 4), 1, UsilValueKind.UInt));
		return Copy(sum);
	}

	/// <summary>
	/// Whether the value <paramref name="value"/>, which the shift <paramref name="shift"/> reads, still holds at every access
	/// through the word index <paramref name="word"/>.
	/// </summary>
	/// <remarks>
	/// A value in a register of its own keeps it. A value read in place from a variable (see <see cref="FindAliasLoads"/>), or
	/// computed into one, holds until the variable is written: then every access chain with the index, and every use of those
	/// chains, must follow the shift in its block, with no store to the variable and no function call in between.
	/// </remarks>
	private bool IsUnchangedAtWordAccesses(uint value, uint shift, uint word)
	{
		if (IsStableIndex(value))
		{
			return true;
		}
		if (FindVariableRoot(value) is not { } root)
		{
			return false;
		}
		BuildUseIndex();
		if (!definitionSites!.TryGetValue(shift, out (SpirvBlock Block, int Index) site))
		{
			return false;
		}
		SpirvBlock block = site.Block;
		Dictionary<uint, int> chainUses = [];
		int last = -1;
		for (int i = site.Index + 1; i < block.Instructions.Count; i++)
		{
			SpirvInstruction instruction = block.Instructions[i];
			foreach (uint chain in chainUses.Keys.ToList())
			{
				if (UsesId(instruction, chain))
				{
					chainUses[chain]++;
					last = i;
				}
			}
			if (instruction.Op is SpirvOp.AccessChain or SpirvOp.InBoundsAccessChain && UsesId(instruction, word))
			{
				chainUses[instruction[1]] = 0;
				last = i;
			}
		}
		if (chainUses.Count == 0 || chainUseCounts!.GetValueOrDefault(word) != chainUses.Count || chainUses.Any(c => CountUses(c.Key) != c.Value))
		{
			return false;
		}
		for (int i = site.Index + 1; i < last; i++)
		{
			SpirvInstruction instruction = block.Instructions[i];
			if (instruction.Op is SpirvOp.Store or SpirvOp.CopyMemory && GetRoot(instruction[0]) == root || instruction.Op == SpirvOp.FunctionCall)
			{
				return false;
			}
		}
		return true;
	}

	/// <summary>
	/// The variable whose register holds <paramref name="value"/>: the variable a load read in place, or the variable the value
	/// was computed into, through copies, bit casts and component extracts that the converter writes without an instruction.
	/// </summary>
	/// <returns>The variable, or null when the value has none of these forms.</returns>
	private uint? FindVariableRoot(uint value)
	{
		uint current = value;
		for (int depth = 0; depth < 16; depth++)
		{
			if (coalesced.Contains(current) && coalescedStores.TryGetValue(current, out uint pointer))
			{
				return GetRoot(pointer);
			}
			if (!module.Definitions.TryGetValue(current, out SpirvInstruction? definition))
			{
				return null;
			}
			switch (definition.Op)
			{
				case SpirvOp.Load when aliasLoads.Contains(current):
					return GetRoot(definition[2]);
				case SpirvOp.CopyObject:
				case SpirvOp.Bitcast:
				case SpirvOp.CompositeExtract when definition.OperandCount == 4:
					current = definition[2];
					break;
				default:
					return null;
			}
		}
		return null;
	}

	[GeneratedRegex(@"^TGSM(\d+)$", RegexOptions.CultureInvariant)]
	private static partial Regex GroupMemoryName();
}
