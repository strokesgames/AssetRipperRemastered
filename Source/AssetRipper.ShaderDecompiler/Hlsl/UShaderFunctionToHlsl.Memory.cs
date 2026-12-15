using AssetRipper.ShaderDecompiler.Usil;
using System.Globalization;

namespace AssetRipper.ShaderDecompiler.Hlsl;

/// <summary>
/// The writers of memory instructions: raw and structured loads and stores, atomics, counters, append and consume buffers,
/// barriers and buffer queries, on buffers, views and thread group memory.
/// </summary>
/// <remarks>
/// <para>
/// Structured buffer elements are declared as a struct with one <c>data</c> array of dwords (see
/// <see cref="HlslDeclarationBuilder"/>), so a structured access becomes <c>buffer[index].data[dword]</c>, which compiles to the
/// same element and byte offset. Thread group memory is declared the same way, or as a plain dword array when its elements
/// are single dwords or it is raw. Byte address buffers use their Load and Store methods.
/// </para>
/// <para>
/// Atomic operations that return the original value write it to a scratch variable of the destination's type first,
/// because the out parameter must have exactly the type of the memory.
/// </para>
/// </remarks>
internal sealed partial class UShaderFunctionToHlsl
{
	/// <summary>
	/// The sync flags of <see cref="UsilInstructionType.Barrier"/>: threads in the group wait for each other.
	/// </summary>
	private const int SyncThreadsInGroup = 1;

	/// <summary>
	/// The sync flag for thread group shared memory.
	/// </summary>
	private const int SyncGroupMemory = 2;

	/// <summary>
	/// The sync flags for unordered access view memory, in the group or globally.
	/// </summary>
	private const int SyncDeviceMemory = 4 | 8;

	/// <summary>
	/// The loops and conditions whose bodies write memory, found when the first block is written.
	/// </summary>
	private HashSet<UsilInstruction>? blocksWithSideEffects;

	/// <summary>
	/// The attribute a loop or condition is written with: <c>[loop]</c> or <c>[branch]</c> when its body writes memory,
	/// otherwise none.
	/// </summary>
	/// <remarks>
	/// DXBC loops and conditions are real loops and branches: the original compiler did not unroll or flatten them. A
	/// compiler that unrolls a loop or flattens a condition around writes to views or thread group memory fails ("internal
	/// error: flattened side effect"), so such blocks are kept as they were in the original program.
	/// </remarks>
	private string GetBlockAttribute(UsilInstruction block)
	{
		blocksWithSideEffects ??= FindBlocksWithSideEffects(program.Instructions);
		if (!blocksWithSideEffects.Contains(block))
		{
			return string.Empty;
		}
		return block.InstructionType == UsilInstructionType.Loop ? "[loop] " : "[branch] ";
	}

	/// <summary>
	/// Finds the loops and conditions that contain, at any depth, an instruction that writes memory.
	/// </summary>
	public static HashSet<UsilInstruction> FindBlocksWithSideEffects(List<UsilInstruction> instructions)
	{
		HashSet<UsilInstruction> result = new(ReferenceEqualityComparer.Instance);
		Stack<UsilInstruction> open = new();
		foreach (UsilInstruction instruction in instructions)
		{
			switch (instruction.InstructionType)
			{
				case UsilInstructionType.Loop or UsilInstructionType.IfTrue or UsilInstructionType.IfFalse:
					open.Push(instruction);
					break;
				case UsilInstructionType.EndLoop or UsilInstructionType.EndIf:
					if (open.Count > 0)
					{
						open.Pop();
					}
					break;
				case UsilInstructionType.StoreRaw or UsilInstructionType.StoreStructured or UsilInstructionType.StoreUavTyped
					or UsilInstructionType.AtomicOperation or UsilInstructionType.IncrementCounter or UsilInstructionType.DecrementCounter
					or UsilInstructionType.AppendStructured or UsilInstructionType.ConsumeStructured:
					result.UnionWith(open);
					break;
			}
		}
		return result;
	}

	/// <summary>
	/// Whether the function returns nothing, as compute kernels do.
	/// </summary>
	private bool IsVoid => string.Equals(functionInterface.ReturnType, "void", StringComparison.Ordinal);

	/// <summary>
	/// Writes the memory instructions that are not in the main switch.
	/// </summary>
	/// <returns>Whether the instruction was written.</returns>
	private bool WriteMemoryInstruction(UsilInstruction inst)
	{
		List<UsilOperand> s = inst.SrcOperands;
		switch (inst.InstructionType)
		{
			case UsilInstructionType.StoreRaw:
				WriteStoreRaw(inst);
				return true;
			case UsilInstructionType.StoreStructured:
				WriteStoreStructured(inst);
				return true;
			case UsilInstructionType.AtomicOperation:
				WriteAtomic(inst);
				return true;
			case UsilInstructionType.IncrementCounter:
				AssignOrDiscard(inst, $"{ResourceName(s[0])}.IncrementCounter()", UsilValueKind.UInt);
				return true;
			case UsilInstructionType.DecrementCounter:
				AssignOrDiscard(inst, $"{ResourceName(s[0])}.DecrementCounter()", UsilValueKind.UInt);
				return true;
			case UsilInstructionType.AppendElement:
				{
					string element = GetElementTypeName(s[0]);
					AppendLine($"{CommentString(inst)}{element} {inst.ElementLocal} = ({element})0;");
				}
				return true;
			case UsilInstructionType.AppendStructured:
				AppendLine($"{CommentString(inst)}{ResourceName(s[0])}.Append({inst.ElementLocal});");
				return true;
			case UsilInstructionType.ConsumeStructured:
				AppendLine($"{CommentString(inst)}{GetElementTypeName(s[0])} {inst.ElementLocal} = {ResourceName(s[0])}.Consume();");
				return true;
			case UsilInstructionType.Barrier:
				AppendLine($"{CommentString(inst)}{GetBarrierFunction(s.Count > 0 && s[0].ImmInt.Length > 0 ? s[0].ImmInt[0] : SyncThreadsInGroup | SyncGroupMemory)}();");
				return true;
			case UsilInstructionType.BufferInfo:
				WriteBufferInfo(inst);
				return true;
			case UsilInstructionType.SamplePosition:
				WriteSamplePosition(inst);
				return true;
			default:
				return false;
		}
	}

	/// <summary>
	/// The HLSL barrier function of a set of DXBC sync flags.
	/// </summary>
	/// <remarks>
	/// A barrier over thread group memory and views is AllMemoryBarrier, one over views only DeviceMemoryBarrier and one over
	/// thread group memory GroupMemoryBarrier; waiting for the group adds WithGroupSync. A sync that only waits for the
	/// group (the compiler drops the memory flag when there is no thread group memory) is written as
	/// GroupMemoryBarrierWithGroupSync, which compiles back to it.
	/// </remarks>
	public static string GetBarrierFunction(int flags)
	{
		bool group = (flags & SyncGroupMemory) != 0;
		bool device = (flags & SyncDeviceMemory) != 0;
		string name = group && device ? "AllMemoryBarrier" : device ? "DeviceMemoryBarrier" : "GroupMemoryBarrier";
		return (flags & SyncThreadsInGroup) != 0 ? $"{name}WithGroupSync" : name;
	}

	/// <summary>
	/// The struct type of the elements of a structured buffer, as the declaration builder names it.
	/// </summary>
	private static string GetElementTypeName(UsilOperand buffer)
	{
		return $"{ResourceName(buffer)}_Element";
	}

	private void AssignOrDiscard(UsilInstruction inst, string value, UsilValueKind kind)
	{
		if (inst.DestOperand is null || inst.DestOperand.OperandType == UsilOperandType.Null)
		{
			AppendLine($"{CommentString(inst)}{value};");
		}
		else
		{
			Assign(inst, value, kind);
		}
	}

	/// <summary>
	/// The thread group memory an operand names, or null.
	/// </summary>
	private UsilThreadGroupMemory? FindThreadGroupMemory(UsilOperand operand)
	{
		return operand.OperandType == UsilOperandType.ThreadGroupMemory ? program.ThreadGroupMemory.GetValueOrDefault(operand.RegisterIndex) : null;
	}

	/// <summary>
	/// Whether the dwords of a structured view or of thread group memory are declared as <c>int</c>.
	/// </summary>
	private bool HasSignedElements(UsilOperand buffer)
	{
		return FindThreadGroupMemory(buffer)?.SignedElements ?? FindResource(buffer)?.SignedElements ?? false;
	}

	/// <summary>
	/// The dword index expression of a byte offset plus <paramref name="component"/> dwords.
	/// </summary>
	private static string DwordIndex(UsilOperand byteOffset, int component)
	{
		if (byteOffset.IsImmediate)
		{
			int dword = ImmediateBits(byteOffset, 0) / 4 + component;
			return dword.ToString(CultureInfo.InvariantCulture);
		}
		string baseIndex = $"({Parenthesize(Read(byteOffset, UsilValueKind.UInt))} >> 2)";
		return component == 0 ? baseIndex : $"{baseIndex} + {component.ToString(CultureInfo.InvariantCulture)}";
	}

	/// <summary>
	/// The dword of a structured access: <c>buffer[index].data[dword]</c>, or the element local of an append or consume group.
	/// </summary>
	private string StructuredDword(UsilInstruction inst, UsilOperand buffer, UsilOperand index, UsilOperand byteOffset, int component)
	{
		string dword = DwordIndex(byteOffset, component);
		if (inst.ElementLocal is not null)
		{
			return $"{inst.ElementLocal}.data[{dword}]";
		}
		string element = Read(index, UsilValueKind.UInt);
		if (FindThreadGroupMemory(buffer) is { IsDwordArray: true })
		{
			// Single dword elements: the element index plus the dword offset within the element.
			return string.Equals(dword, "0", StringComparison.Ordinal)
				? $"{ResourceName(buffer)}[{element}]"
				: $"{ResourceName(buffer)}[{Parenthesize(element)} + {Parenthesize(dword)}]";
		}
		return $"{ResourceName(buffer)}[{element}].data[{dword}]";
	}

	/// <summary>
	/// The dword of raw thread group memory at a byte address plus <paramref name="component"/> dwords.
	/// </summary>
	private string RawGroupDword(UsilOperand memory, UsilOperand byteAddress, int component)
	{
		if (FindThreadGroupMemory(memory) is { IsSingleDword: true })
		{
			return ResourceName(memory);
		}
		return $"{ResourceName(memory)}.data[{DwordIndex(byteAddress, component)}]";
	}

	/// <summary>
	/// The components a memory operand's mask selects, read as plain indices.
	/// </summary>
	private static int[] GetComponents(UsilOperand operand)
	{
		return operand.Mask.Length > 0 ? operand.Mask : UsilConstants.XyzwMask;
	}

	private void WriteLoadRaw(UsilInstruction inst)
	{
		// Source order: byte address, resource. The resource mask holds the dword of each destination lane.
		List<UsilOperand> s = inst.SrcOperands;
		int[] components = GetComponents(s[1]);
		int laneCount = inst.DestOperand?.Mask.Length ?? components.Length;
		if (FindThreadGroupMemory(s[1]) is not null)
		{
			List<string> lanes = [];
			for (int i = 0; i < laneCount; i++)
			{
				lanes.Add(RawGroupDword(s[1], s[0], components[Math.Min(i, components.Length - 1)] & 3));
			}
			Assign(inst, BuildUInt(lanes, HasSignedElements(s[1])), UsilValueKind.UInt);
			return;
		}
		int count = components.Max(c => c & 3) + 1;
		string method = count == 1 ? "Load" : $"Load{count.ToString(CultureInfo.InvariantCulture)}";
		string swizzle = count == 1 && laneCount == 1 ? string.Empty : ResultSwizzle(s[1]);
		Assign(inst, $"{ResourceName(s[1])}.{method}({Read(s[0], UsilValueKind.UInt)}){swizzle}", UsilValueKind.UInt);
	}

	private void WriteLoadStructured(UsilInstruction inst)
	{
		// Source order: element index, byte offset, resource. Each destination lane reads the dword its swizzle selects.
		List<UsilOperand> s = inst.SrcOperands;
		int[] components = GetComponents(s[2]);
		int laneCount = inst.DestOperand?.Mask.Length ?? components.Length;
		List<string> lanes = [];
		for (int i = 0; i < laneCount; i++)
		{
			lanes.Add(StructuredDword(inst, s[2], s[0], s[1], components[Math.Min(i, components.Length - 1)] & 3));
		}
		Assign(inst, BuildUInt(lanes, HasSignedElements(s[2])), UsilValueKind.UInt);
	}

	/// <summary>
	/// Combines dword expressions into a uint vector; <paramref name="signed"/> dwords are reinterpreted.
	/// </summary>
	private static string BuildUInt(List<string> lanes, bool signed)
	{
		if (signed)
		{
			lanes = lanes.Select(l => $"asuint({l})").ToList();
		}
		return lanes.Count == 1 ? lanes[0] : $"uint{lanes.Count.ToString(CultureInfo.InvariantCulture)}({string.Join(", ", lanes)})";
	}

	private void WriteStoreRaw(UsilInstruction inst)
	{
		// Source order: memory (its mask holds the written dwords), byte address, value (one lane per written dword).
		List<UsilOperand> s = inst.SrcOperands;
		int[] components = GetComponents(s[0]);
		if (FindThreadGroupMemory(s[0]) is { } memory)
		{
			for (int i = 0; i < components.Length; i++)
			{
				AppendLine($"{CommentString(inst)}{RawGroupDword(s[0], s[1], components[i] & 3)} = {ReadDword(s[2], i, memory.SignedElements)};");
			}
			return;
		}
		string address = Read(s[1], UsilValueKind.UInt);
		bool contiguous = components.Select((c, i) => (c & 3) == i).All(b => b);
		if (contiguous)
		{
			string method = components.Length == 1 ? "Store" : $"Store{components.Length.ToString(CultureInfo.InvariantCulture)}";
			AppendLine($"{CommentString(inst)}{ResourceName(s[0])}.{method}({address}, {Read(s[2], UsilValueKind.UInt)});");
			return;
		}
		for (int i = 0; i < components.Length; i++)
		{
			int component = components[i] & 3;
			string laneAddress = component == 0 ? address : $"{Parenthesize(address)} + {(component * 4).ToString(CultureInfo.InvariantCulture)}u";
			AppendLine($"{CommentString(inst)}{ResourceName(s[0])}.Store({laneAddress}, {ReadDword(s[2], i, false)});");
		}
	}

	private void WriteStoreStructured(UsilInstruction inst)
	{
		// Source order: buffer (its mask holds the written dwords), element index, byte offset, value.
		List<UsilOperand> s = inst.SrcOperands;
		int[] components = GetComponents(s[0]);
		bool signed = HasSignedElements(s[0]);
		for (int i = 0; i < components.Length; i++)
		{
			AppendLine($"{CommentString(inst)}{StructuredDword(inst, s[0], s[1], s[2], components[i] & 3)} = {ReadDword(s[3], i, signed)};");
		}
	}

	/// <summary>
	/// Reads lane <paramref name="lane"/> of a value as the bits of one dword.
	/// </summary>
	private static string ReadDword(UsilOperand value, int lane, bool signed)
	{
		UsilOperand part = value.GetValueCount() <= 1 ? value : SelectLanes(value, [Math.Min(lane, value.GetValueCount() - 1)]);
		return Read(part, signed ? UsilValueKind.Int : UsilValueKind.UInt);
	}

	private void WriteAtomic(UsilInstruction inst)
	{
		// Source order: memory, address, value[, new value], operation.
		List<UsilOperand> s = inst.SrcOperands;
		UsilAtomicOperation operation = UsilInstructionKinds.GetAtomicOperation(inst);
		UsilOperand target = s[0];
		UsilOperand address = s[1];
		UsilResource? view = target.OperandType == UsilOperandType.UavRegister ? FindResource(target) : null;
		UsilThreadGroupMemory? memory = FindThreadGroupMemory(target);
		bool signed = operation is UsilAtomicOperation.MaxSigned or UsilAtomicOperation.MinSigned;
		UsilValueKind kind = view is not null && !view.IsBuffer
			? view.ElementKind == UsilValueKind.Int ? UsilValueKind.Int : UsilValueKind.UInt
			: signed ? UsilValueKind.Int : UsilValueKind.UInt;

		List<string> values = [];
		for (int i = 2; i < s.Count - 1; i++)
		{
			values.Add(Read(s[i], kind));
		}
		string? original = null;
		if (inst.DestOperand is { } dest && dest.OperandType != UsilOperandType.Null)
		{
			original = $"atomic{scratchCount++}";
			AppendLine($"{CommentString(inst)}{TypeName(kind)} {original};");
			values.Add(original);
		}
		string function = GetAtomicFunction(operation);
		string statement;
		if (view is { Type: UsilResourceType.ByteAddressBuffer })
		{
			statement = $"{ResourceName(target)}.{function}({Read(address, UsilValueKind.UInt)}, {string.Join(", ", values)})";
		}
		else
		{
			string location;
			if (memory is { IsRaw: true })
			{
				location = RawGroupDword(target, address, 0);
			}
			else if (memory is not null || view is { Type: UsilResourceType.StructuredBuffer })
			{
				location = StructuredDword(inst, target, SelectLanes(address, [0]), SelectLanes(address, [1]), 0);
			}
			else
			{
				location = $"{ResourceName(target)}[{Read(address, UsilValueKind.UInt)}]";
			}
			statement = $"{function}({location}, {string.Join(", ", values)})";
		}
		AppendLine($"{CommentString(inst)}{statement};");
		if (original is not null)
		{
			Assign(inst, original, kind);
		}
	}

	/// <summary>
	/// The HLSL intrinsic of an atomic operation.
	/// </summary>
	public static string GetAtomicFunction(UsilAtomicOperation operation)
	{
		return operation switch
		{
			UsilAtomicOperation.And => "InterlockedAnd",
			UsilAtomicOperation.Or => "InterlockedOr",
			UsilAtomicOperation.Xor => "InterlockedXor",
			UsilAtomicOperation.MaxSigned or UsilAtomicOperation.MaxUnsigned => "InterlockedMax",
			UsilAtomicOperation.MinSigned or UsilAtomicOperation.MinUnsigned => "InterlockedMin",
			UsilAtomicOperation.Exchange => "InterlockedExchange",
			UsilAtomicOperation.CompareExchange => "InterlockedCompareExchange",
			UsilAtomicOperation.CompareStore => "InterlockedCompareStore",
			_ => "InterlockedAdd",
		};
	}

	private void WriteSamplePosition(UsilInstruction inst)
	{
		// Source order: resource (or null for the render target), whose mask moves (x, y, 0, 0) into the destination lanes; sample index.
		List<UsilOperand> s = inst.SrcOperands;
		string index = Read(s[1], UsilValueKind.Int);
		string position = s[0].OperandType == UsilOperandType.ResourceRegister
			? $"{ResourceName(s[0])}.GetSamplePosition({index})"
			: $"GetRenderTargetSamplePosition({index})";
		Assign(inst, $"float4({position}, 0.0, 0.0){ResultSwizzle(s[0], true)}", UsilValueKind.Float);
	}

	private void WriteBufferInfo(UsilInstruction inst)
	{
		// Source order: resource, whose mask moves the element count (component x) into the destination lanes.
		List<UsilOperand> s = inst.SrcOperands;
		if (inst.DestOperand is null || inst.DestOperand.OperandType == UsilOperandType.Null)
		{
			return;
		}
		UsilResource? resource = FindResource(s[0]);
		string scratch = $"bufinfo{scratchCount++}";
		AppendLine($"{CommentString(inst)}uint2 {scratch} = 0;");
		string arguments = resource?.Type == UsilResourceType.StructuredBuffer ? $"{scratch}.x, {scratch}.y" : $"{scratch}.x";
		AppendLine($"{CommentString(inst)}{ResourceName(s[0])}.GetDimensions({arguments});");
		int[] components = GetComponents(s[0]);
		List<string> lanes = components.Select(c => (c & 3) == 0 ? $"{scratch}.x" : "0u").ToList();
		Assign(inst, BuildUInt(lanes, false), UsilValueKind.UInt);
	}
}
