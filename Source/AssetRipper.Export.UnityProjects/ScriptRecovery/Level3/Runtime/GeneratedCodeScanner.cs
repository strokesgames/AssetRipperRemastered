using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using Iced.Intel;
using System.Collections.Frozen;
using System.Runtime.InteropServices;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

/// <summary>
/// Counts what generated x86-64 code does with the runtime.
/// </summary>
/// <remarks>
/// It reads the instructions in the order of their addresses. Where jumps lead to, it goes on with what the registers have in common on
/// all ways there, and forgets everything if a jump comes from below. What it knows about a register is therefore true whichever way the
/// code got there.
/// </remarks>
internal sealed class GeneratedCodeScanner : IGeneratedCodeScanner
{
	private const int RegisterCount = 16;
	private const int MaximumInstructionLength = 15;

	/// <summary>
	/// In place of the number of a value: the ways to a place leave different ones.
	/// </summary>
	private const int Different = -1;

	private readonly InstructionInfoFactory information = new();
	private readonly INativeImage image;
	private readonly IMetadataUsages usages;
	private readonly FrozenSet<ulong> managed;
	private readonly bool isWindows;
	private readonly int[] registers = new int[RegisterCount];
	private readonly List<Origin> values = [];
	private readonly List<Instruction> instructions = [];
	private readonly Dictionary<ulong, int> jumpTargets = [];
	private readonly Dictionary<ulong, Snapshot> snapshots = [];
	private readonly Stack<int[]> unusedRegisters = [];
	private byte[] bytes = [];
	private (int Value, int Offset, bool IsPointer)? flagTest;
	private (int Value, int Bit)? bitTest;
	private (int Base, long Offset)? lastStore;

	/// <summary>
	/// The numbers so far.
	/// </summary>
	public GeneratedCodeCounts Counts { get; } = new();

	/// <param name="image">The image.</param>
	/// <param name="usages">The metadata slots.</param>
	/// <param name="managed">The addresses at which methods start.</param>
	public GeneratedCodeScanner(INativeImage image, IMetadataUsages usages, FrozenSet<ulong> managed)
	{
		this.image = image;
		this.usages = usages;
		this.managed = managed;
		isWindows = image.Platform is NativePlatform.Windows;
	}

	/// <summary>
	/// Reads one method.
	/// </summary>
	/// <param name="start">The address of its first instruction.</param>
	/// <param name="maximumLength">The number of bytes after which something else begins.</param>
	/// <param name="methodInfo">The register that certainly has the method's own <c>MethodInfo</c>, or null.</param>
	public void Scan(ulong start, int maximumLength, NativeRegister? methodInfo)
	{
		ulong end = Decode(start, maximumLength);
		values.Clear();
		foreach (Snapshot unused in snapshots.Values)
		{
			unusedRegisters.Push(unused.Registers);
		}
		snapshots.Clear();
		ForgetAll();
		if (methodInfo is { } register)
		{
			SetNew(Register.RAX + register.Index, new Origin(OriginKind.MethodInfo, 0, 0, 0));
		}
		bool isReachedFromAbove = true;
		foreach (Instruction instruction in instructions)
		{
			if (jumpTargets.TryGetValue(instruction.IP, out int jumps))
			{
				Enter(instruction.IP, jumps, isReachedFromAbove);
			}
			isReachedFromAbove = true;
			CountMemoryAccess(instruction);
			switch (instruction.FlowControl)
			{
				case FlowControl.Next:
					Follow(instruction);
					break;
				case FlowControl.Call or FlowControl.IndirectCall:
					CountCall(instruction, start, end);
					bool isMethod = instruction.Op0Kind is OpKind.NearBranch64 && !managed.Contains(instruction.NearBranchTarget) && IsMethodSlot(values[Get(isWindows ? Register.RDX : Register.RSI)]);
					ForgetAfterCall();
					if (isMethod)
					{
						SetNew(Register.RAX, new Origin(OriginKind.FoundMethod, 0, 0, 0));
					}
					break;
				case FlowControl.ConditionalBranch:
					(int, int, bool)? test = flagTest;
					flagTest = instruction.ConditionCode is ConditionCode.e ? test : null;
					CountCall(instruction, start, end);
					TakeSnapshot(instruction);
					flagTest = instruction.ConditionCode is ConditionCode.ne ? test : null;
					break;
				default:
					CountCall(instruction, start, end);
					TakeSnapshot(instruction);
					ForgetAll();
					isReachedFromAbove = false;
					break;
			}
		}
	}

	/// <summary>
	/// Keeps the registers for the place that a jump leads to. If there is another jump to the same place, only what is the same in both
	/// is kept.
	/// </summary>
	private void TakeSnapshot(in Instruction jump)
	{
		if (jump.Op0Kind is not OpKind.NearBranch64 || jump.NearBranchTarget <= jump.IP)
		{
			return;
		}
		ref Snapshot snapshot = ref CollectionsMarshal.GetValueRefOrAddDefault(snapshots, jump.NearBranchTarget, out bool exists);
		if (exists)
		{
			KeepSame(snapshot.Registers, registers);
			snapshot = new Snapshot(snapshot.Registers, snapshot.FlagTest == flagTest ? flagTest : null, snapshot.LastStore == lastStore ? lastStore : null, snapshot.BitTest == bitTest ? bitTest : null, snapshot.Jumps + 1);
			return;
		}
		int[] copy = unusedRegisters.TryPop(out int[]? unused) ? unused : new int[RegisterCount];
		registers.CopyTo(copy, 0);
		snapshot = new Snapshot(copy, flagTest, lastStore, bitTest, 1);
	}

	/// <summary>
	/// Goes on at the target of jumps with what is known on all ways there. If one comes from below, that is nothing.
	/// </summary>
	private void Enter(ulong address, int jumps, bool isReachedFromAbove)
	{
		if (!snapshots.TryGetValue(address, out Snapshot snapshot) || snapshot.Jumps != jumps)
		{
			ForgetAll();
			return;
		}
		if (isReachedFromAbove)
		{
			KeepSame(snapshot.Registers, registers);
		}
		flagTest = isReachedFromAbove && snapshot.FlagTest != flagTest ? null : snapshot.FlagTest;
		lastStore = isReachedFromAbove && snapshot.LastStore != lastStore ? null : snapshot.LastStore;
		bitTest = isReachedFromAbove && snapshot.BitTest != bitTest ? null : snapshot.BitTest;
		for (int i = 0; i < RegisterCount; i++)
		{
			if (snapshot.Registers[i] == Different)
			{
				SetNew(Register.RAX + i, default);
			}
			else
			{
				registers[i] = snapshot.Registers[i];
			}
		}
	}

	private static void KeepSame(int[] known, int[] other)
	{
		for (int i = 0; i < RegisterCount; i++)
		{
			if (known[i] != other[i])
			{
				known[i] = Different;
			}
		}
	}

	/// <summary>
	/// Decodes a method up to the padding behind it, and collects the targets of its jumps.
	/// </summary>
	private ulong Decode(ulong start, int maximumLength)
	{
		instructions.Clear();
		jumpTargets.Clear();
		if (bytes.Length < maximumLength + MaximumInstructionLength)
		{
			bytes = new byte[(maximumLength + MaximumInstructionLength) * 2];
		}
		int length = image.ReadAvailable(start, bytes.AsSpan(0, maximumLength + MaximumInstructionLength));
		Decoder decoder = Decoder.Create(64, new ByteArrayCodeReader(bytes, 0, length));
		decoder.IP = start;
		ulong end = start + (ulong)int.Min(maximumLength, length);
		while (decoder.IP < end)
		{
			decoder.Decode(out Instruction instruction);
			if (instruction.IsInvalid || instruction.Mnemonic is Mnemonic.Int3)
			{
				return instruction.IP;
			}
			instructions.Add(instruction);
			if (instruction.Op0Kind is OpKind.NearBranch64)
			{
				jumpTargets[instruction.NearBranchTarget] = jumpTargets.GetValueOrDefault(instruction.NearBranchTarget) + 1;
			}
		}
		return end;
	}

	/// <summary>
	/// Updates the registers after an ordinary instruction.
	/// </summary>
	private void Follow(in Instruction instruction)
	{
		if (instruction is { Mnemonic: Mnemonic.Test, Op0Kind: OpKind.Memory, Op1Kind: OpKind.Immediate8, MemorySize: MemorySize.UInt8 or MemorySize.Int8 }
			&& IsPlainOffset(instruction) && byte.IsPow2(instruction.Immediate8))
		{
			bitTest = (Get(instruction.MemoryBase), GetOffset(instruction) * 8 + byte.Log2(instruction.Immediate8));
		}
		bool isWholeRegister = instruction.Op0Kind is OpKind.Register && instruction.Op0Register.IsGPR64();
		if (isWholeRegister && instruction.Mnemonic is Mnemonic.Mov && instruction.Op1Kind is OpKind.Register)
		{
			registers[instruction.Op0Register - Register.RAX] = Get(instruction.Op1Register);
			return;
		}
		if (isWholeRegister && instruction.Mnemonic is Mnemonic.Mov && instruction.Op1Kind is OpKind.Memory)
		{
			SetNew(instruction.Op0Register, GetLoadOrigin(instruction));
			return;
		}
		if (isWholeRegister && instruction.Mnemonic is Mnemonic.Lea)
		{
			SetNew(instruction.Op0Register, GetAddressOrigin(instruction));
			return;
		}
		if (isWholeRegister && instruction.Mnemonic is Mnemonic.Add && instruction.Op1Kind is OpKind.Immediate8to64 or OpKind.Immediate32to64)
		{
			SetNew(instruction.Op0Register, new Origin(OriginKind.Address, 0, Get(instruction.Op0Register), unchecked((int)instruction.GetImmediate(1))));
			flagTest = null;
			return;
		}
		if (instruction.Mnemonic is Mnemonic.Mov && instruction.Op0Kind is OpKind.Register && instruction.Op1Kind is OpKind.Immediate32 or OpKind.Immediate64)
		{
			SetNew(instruction.Op0Register, new Origin(OriginKind.Constant, 0, 0, 0));
			return;
		}
		if (instruction.Mnemonic is Mnemonic.Cmp)
		{
			flagTest = instruction is { Op0Kind: OpKind.Memory, MemorySize: MemorySize.UInt32 or MemorySize.Int32 or MemorySize.UInt64 or MemorySize.Int64 } && IsPlainOffset(instruction)
				&& instruction.GetOpKind(1) is not OpKind.Register && instruction.GetImmediate(1) == 0
					? (Get(instruction.MemoryBase), GetOffset(instruction), instruction.MemorySize is MemorySize.UInt64 or MemorySize.Int64)
					: null;
			return;
		}
		InstructionInfo info = information.GetInfo(instruction);
		foreach (UsedRegister used in info.GetUsedRegisters())
		{
			if (used.Access is OpAccess.Write or OpAccess.CondWrite or OpAccess.ReadWrite or OpAccess.ReadCondWrite && used.Register.IsGPR())
			{
				SetNew(used.Register, default);
			}
		}
		if (instruction.RflagsModified != RflagsBits.None)
		{
			flagTest = null;
		}
	}

	private Origin GetLoadOrigin(in Instruction instruction)
	{
		if (instruction.IsIPRelativeMemoryOperand)
		{
			return GetSlotOrigin(instruction.IPRelativeMemoryAddress);
		}
		if (!IsPlainOffset(instruction))
		{
			return default;
		}
		int address = Get(instruction.MemoryBase);
		int offset = GetOffset(instruction);
		// Clang often takes the address of the slot first.
		return offset == 0 && values[address].Kind is OriginKind.SlotAddress ? GetSlotOrigin(values[address].Address) : new Origin(OriginKind.Load, 0, address, offset);
	}

	/// <summary>
	/// What a metadata slot holds.
	/// </summary>
	private Origin GetSlotOrigin(ulong address)
	{
		return usages.Find(address) is { } usage ? new Origin(usage.Kind is MetadataUsageKind.Class ? OriginKind.Class : OriginKind.OtherMetadata, address, 0, 0) : default;
	}

	private Origin GetAddressOrigin(in Instruction instruction)
	{
		if (instruction.IsIPRelativeMemoryOperand)
		{
			OriginKind kind = usages.Find(instruction.IPRelativeMemoryAddress) is null ? OriginKind.Constant : OriginKind.SlotAddress;
			return new Origin(kind, instruction.IPRelativeMemoryAddress, 0, 0);
		}
		return IsPlainOffset(instruction)
			? new Origin(OriginKind.Address, 0, Get(instruction.MemoryBase), GetOffset(instruction))
			: default;
	}

	/// <summary>
	/// Counts an access through a pointer that comes from a class, and remembers where the last reference was stored.
	/// </summary>
	private void CountMemoryAccess(in Instruction instruction)
	{
		if (instruction.Op0Kind is not OpKind.Memory && instruction.Op1Kind is not OpKind.Memory || instruction.Mnemonic is Mnemonic.Lea or Mnemonic.Nop)
		{
			return;
		}
		if (IsPlainOffset(instruction))
		{
			int offset = GetOffset(instruction);
			Origin pointer = values[Get(instruction.MemoryBase)];
			if (pointer.Kind is OriginKind.Load && values[pointer.Base].Kind is OriginKind.Class)
			{
				GeneratedCodeCounts.Increase(Counts.StaticAccesses, new StaticAccess(values[pointer.Base].Address, pointer.Offset, offset, instruction.MemorySize.GetSize()));
			}
			if (pointer.Kind is OriginKind.Load && instruction.Mnemonic is Mnemonic.Mov && instruction.Op1Kind is OpKind.Memory && instruction.MemorySize is MemorySize.UInt64 && offset >= 0 && offset % 8 == 0)
			{
				CountTableAccess(pointer);
			}
			if (instruction.Mnemonic is Mnemonic.Mov && instruction.Op0Kind is OpKind.Memory && instruction.MemorySize is MemorySize.UInt64)
			{
				lastStore = GetLocation(Get(instruction.MemoryBase), offset);
				if (instruction.Op1Kind is OpKind.Register && instruction.Op1Register.IsGPR64() && values[Get(instruction.Op1Register)] is { Kind: OriginKind.Load } stored && IsMethodSlot(values[stored.Base]))
				{
					GeneratedCodeCounts.Increase(Counts.VirtualMethodPointers, stored.Offset);
				}
			}
		}
	}

	/// <summary>
	/// Counts the use of a table of pointers if the method has found it through its own <c>MethodInfo</c>.
	/// </summary>
	private void CountTableAccess(Origin table)
	{
		Origin container = values[table.Base];
		if (container.Kind is OriginKind.MethodInfo)
		{
			GeneratedCodeCounts.Increase(Counts.MethodContexts, table.Offset);
		}
		else if (container.Kind is OriginKind.Load && values[container.Base].Kind is OriginKind.MethodInfo)
		{
			GeneratedCodeCounts.Increase(Counts.ClassContexts, new ClassContextAccess(container.Offset, table.Offset));
		}
	}

	private void CountCall(in Instruction instruction, ulong start, ulong end)
	{
		if (instruction.Op0Kind is not OpKind.NearBranch64)
		{
			CountVirtualCall(instruction);
			return;
		}
		ulong target = instruction.NearBranchTarget;
		if (managed.Contains(target) || (instruction.FlowControl is not FlowControl.Call && target >= start && target < end))
		{
			return;
		}
		CallTargetUse use = Counts.GetCall(target);
		use.Calls++;
		int argument = Get(isWindows ? Register.RCX : Register.RDI);
		Origin origin = values[argument];
		switch (origin.Kind)
		{
			case OriginKind.SlotAddress:
				use.SlotAddresses++;
				break;
			case OriginKind.Constant:
				use.OtherConstants++;
				break;
			case OriginKind.Class:
				use.Classes++;
				break;
			case OriginKind.OtherMetadata:
				use.OtherMetadata++;
				break;
		}
		if (GetLocation(argument, 0) == lastStore)
		{
			use.StoredAddresses++;
		}
		if (flagTest is { } test && test.Value == argument)
		{
			GeneratedCodeCounts.Increase(test.IsPointer ? use.SkippedByPointer : use.SkippedByOffset, test.Offset);
			if (bitTest is { } tested && tested.Value == argument)
			{
				use.TestedBits[tested.Bit] = use.TestedBits.GetValueOrDefault(tested.Bit) + 1;
			}
			if (test.IsPointer && (origin.Kind is OriginKind.MethodInfo || IsMethodSlot(origin)))
			{
				GeneratedCodeCounts.Increase(use.SkippedByPointerOfMethod, test.Offset);
			}
		}
	}

	/// <summary>
	/// Whether a value comes from a metadata slot with the <c>MethodInfo</c> of a method.
	/// </summary>
	private bool IsMethodSlot(Origin origin)
	{
		return origin.Kind is OriginKind.OtherMetadata && usages.Find(origin.Address)?.Kind is MetadataUsageKind.Method or MetadataUsageKind.GenericMethod;
	}

	/// <summary>
	/// Writes an address as an offset from a value that is not itself such a sum.
	/// </summary>
	private (int Base, long Offset) GetLocation(int value, long offset)
	{
		while (values[value].Kind is OriginKind.Address)
		{
			offset += values[value].Offset;
			value = values[value].Base;
		}
		return (value, offset);
	}

	/// <summary>
	/// Counts a call through a pointer that comes from the same structure as another argument.
	/// </summary>
	private void CountVirtualCall(in Instruction instruction)
	{
		Origin pointer = instruction.Op0Kind switch
		{
			OpKind.Register when instruction.Op0Register.IsGPR64() => values[Get(instruction.Op0Register)],
			OpKind.Memory when IsPlainOffset(instruction) => new Origin(OriginKind.Load, 0, Get(instruction.MemoryBase), GetOffset(instruction)),
			_ => default,
		};
		if (pointer.Kind is OriginKind.Load && IsGenericContext(values[pointer.Base]) && Array.IndexOf(registers, pointer.Base) >= 0)
		{
			// The function that calls a method of any type gets the pointer of the method besides, and is not the method itself.
			if (!registers.Any(r => values[r] is { Kind: OriginKind.Load } other && other.Base == pointer.Base && other.Offset != pointer.Offset))
			{
				GeneratedCodeCounts.Increase(Counts.MethodPointers, pointer.Offset);
			}
			return;
		}
		if (pointer.Kind is OriginKind.Load && values[pointer.Base].Kind is OriginKind.FoundMethod && Array.IndexOf(registers, pointer.Base) >= 0)
		{
			GeneratedCodeCounts.Increase(Counts.VirtualMethodPointers, pointer.Offset);
			return;
		}
		// The class itself is the first field of the object.
		if (pointer.Kind is not OriginKind.Load || values[pointer.Base] is not { Kind: OriginKind.Load, Offset: 0 })
		{
			return;
		}
		for (int i = 0; i < RegisterCount; i++)
		{
			// Two registers can hold the same value, which counts once.
			int argument = registers[i];
			Origin other = values[argument];
			if (other.Kind is OriginKind.Load && other.Base == pointer.Base && other.Offset != pointer.Offset && Array.IndexOf(registers, argument) == i)
			{
				GeneratedCodeCounts.Increase(Counts.VirtualEntries, pointer.Offset);
				GeneratedCodeCounts.Increase(Counts.VirtualMethodDistances, other.Offset - pointer.Offset);
			}
		}
	}

	/// <summary>
	/// Whether a value comes from a table that the method has found through its own <c>MethodInfo</c>.
	/// </summary>
	private bool IsGenericContext(Origin entry)
	{
		if (entry.Kind is not OriginKind.Load || values[entry.Base] is not { Kind: OriginKind.Load } table)
		{
			return false;
		}
		Origin container = values[table.Base];
		return container.Kind is OriginKind.MethodInfo || (container.Kind is OriginKind.Load && values[container.Base].Kind is OriginKind.MethodInfo);
	}

	private void ForgetAll()
	{
		for (int i = 0; i < RegisterCount; i++)
		{
			SetNew(Register.RAX + i, default);
		}
		flagTest = null;
		bitTest = null;
		lastStore = null;
	}

	private void ForgetAfterCall()
	{
		for (int i = 0; i < RegisterCount; i++)
		{
			Register register = Register.RAX + i;
			bool isPreserved = register is Register.RBX or Register.RBP or Register.RSP or (>= Register.R12 and <= Register.R15)
				|| (isWindows && register is Register.RSI or Register.RDI);
			if (!isPreserved)
			{
				SetNew(register, default);
			}
		}
		flagTest = null;
		bitTest = null;
		lastStore = null;
	}

	private int Get(Register register)
	{
		return registers[register.GetFullRegister() - Register.RAX];
	}

	private void SetNew(Register register, Origin origin)
	{
		values.Add(origin);
		registers[register.GetFullRegister() - Register.RAX] = values.Count - 1;
	}

	private static bool IsPlainOffset(in Instruction instruction)
	{
		return instruction.MemoryBase.IsGPR64() && instruction.MemoryIndex is Register.None && instruction.SegmentPrefix is not (Register.FS or Register.GS)
			&& instruction.MemoryBase is not Register.RSP;
	}

	/// <summary>
	/// The constant part of an address, which can be negative.
	/// </summary>
	private static int GetOffset(in Instruction instruction)
	{
		return unchecked((int)instruction.MemoryDisplacement64);
	}

	/// <summary>
	/// Where a value comes from.
	/// </summary>
	private enum OriginKind : byte
	{
		/// <summary>Not known.</summary>
		Unknown,
		/// <summary>The address of a metadata slot.</summary>
		SlotAddress,
		/// <summary>A number, or an address in the image that is no metadata slot.</summary>
		Constant,
		/// <summary>A class from a metadata slot.</summary>
		Class,
		/// <summary>Anything else from a metadata slot.</summary>
		OtherMetadata,
		/// <summary>The <c>MethodInfo</c> of the method itself.</summary>
		MethodInfo,
		/// <summary>What a function of the runtime returns that has got the <c>MethodInfo</c> of another method.</summary>
		FoundMethod,
		/// <summary>Eight bytes read at an offset from another value.</summary>
		Load,
		/// <summary>An offset from another value.</summary>
		Address,
	}

	/// <summary>
	/// Where a value comes from.
	/// </summary>
	/// <param name="Kind">What it is.</param>
	/// <param name="Address">The metadata slot.</param>
	/// <param name="Base">The number of the other value.</param>
	/// <param name="Offset">The offset from the other value.</param>
	private readonly record struct Origin(OriginKind Kind, ulong Address, int Base, int Offset);

	/// <summary>
	/// What is known at a jump.
	/// </summary>
	/// <param name="Registers">The number of the value in each register, or <see cref="Different"/>.</param>
	/// <param name="FlagTest">The test before the jump.</param>
	/// <param name="LastStore">The last store before the jump.</param>
	/// <param name="BitTest">The last test of a single bit before the jump.</param>
	/// <param name="Jumps">The number of jumps that were seen.</param>
	private readonly record struct Snapshot(int[] Registers, (int, int, bool)? FlagTest, (int, long)? LastStore, (int, int)? BitTest, int Jumps);
}
