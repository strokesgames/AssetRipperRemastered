using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native.Arm64;
using Iced.Intel;
using System.Buffers.Binary;
using System.Collections.Frozen;
using System.Runtime.InteropServices;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

/// <summary>
/// Counts what generated ARM64 code does with the runtime.
/// </summary>
/// <remarks>
/// It works like <see cref="GeneratedCodeScanner"/> and gives the same numbers. The differences come from the processor: an address takes
/// two instructions, the address of a metadata slot is read from a table that the loader fills, and there are more registers.
/// </remarks>
internal sealed class Arm64GeneratedCodeScanner : IGeneratedCodeScanner
{
	private const int RegisterCount = 32;
	private const int FirstPreserved = 19;
	private const int LastPreserved = 29;
	private const int PointerSize = 8;
	private const int NumberSize = 4;

	/// <summary>
	/// In place of the number of a value: the ways to a place leave different ones.
	/// </summary>
	private const int Different = -1;

	private readonly INativeImage image;
	private readonly IMetadataUsages usages;
	private readonly FrozenSet<ulong> managed;
	private readonly int[] registers = new int[RegisterCount];
	private readonly List<Origin> values = [];
	private readonly List<Arm64Code> instructions = [];
	private readonly Dictionary<ulong, int> jumpTargets = [];
	private readonly Dictionary<ulong, Snapshot> snapshots = [];
	private byte[] bytes = [];
	private (int Base, long Offset)? lastStore;
	private (int Value, long Offset, bool IsPointer)? skipped;
	private (int Value, long Bit)? bitTest;

	/// <inheritdoc/>
	public GeneratedCodeCounts Counts { get; } = new();

	/// <param name="image">The image.</param>
	/// <param name="usages">The metadata slots.</param>
	/// <param name="managed">The addresses at which methods start.</param>
	public Arm64GeneratedCodeScanner(INativeImage image, IMetadataUsages usages, FrozenSet<ulong> managed)
	{
		this.image = image;
		this.usages = usages;
		this.managed = managed;
	}

	/// <inheritdoc/>
	public void Scan(ulong start, int maximumLength, NativeRegister? methodInfo)
	{
		ulong end = Decode(start, maximumLength);
		values.Clear();
		snapshots.Clear();
		ForgetAll();
		if (methodInfo is { } register)
		{
			Set(register.Index, new Origin(OriginKind.MethodInfo, 0, 0, 0));
		}
		bool isReachedFromAbove = true;
		foreach (Arm64Code code in instructions)
		{
			if (jumpTargets.TryGetValue(code.Address, out int jumps))
			{
				Enter(code.Address, jumps, isReachedFromAbove);
			}
			isReachedFromAbove = true;
			switch (code.FlowControl)
			{
				case FlowControl.Next:
					Follow(code);
					break;
				case FlowControl.Call or FlowControl.IndirectCall:
					CountCall(code, start, end);
					bool isMethod = code.HasTarget && !managed.Contains(code.Target) && IsMethodSlot(values[registers[1]]);
					ForgetAfterCall();
					if (isMethod)
					{
						Set(0, new Origin(OriginKind.FoundMethod, 0, 0, 0));
					}
					break;
				case FlowControl.ConditionalBranch:
					(int, long, bool)? tested = FindTest(code, out bool isZeroIfTaken);
					TakeSnapshot(code, isZeroIfTaken ? tested : null);
					skipped = isZeroIfTaken ? null : tested;
					bitTest = FindBitTest(code) ?? bitTest;
					break;
				default:
					CountCall(code, start, end);
					TakeSnapshot(code, skipped);
					ForgetAll();
					isReachedFromAbove = false;
					break;
			}
		}
	}

	/// <summary>
	/// Decodes a method and collects the targets of its jumps.
	/// </summary>
	/// <returns>The address behind the method.</returns>
	private ulong Decode(ulong start, int maximumLength)
	{
		instructions.Clear();
		jumpTargets.Clear();
		if (bytes.Length < maximumLength)
		{
			bytes = new byte[maximumLength * 2];
		}
		int length = image.ReadAvailable(start, bytes.AsSpan(0, maximumLength));
		for (int offset = 0; offset + Arm64Code.Size <= length; offset += Arm64Code.Size)
		{
			Arm64Code code = Arm64Code.Decode(start + (ulong)offset, BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(offset)));
			instructions.Add(code);
			if (code.HasTarget)
			{
				jumpTargets[code.Target] = jumpTargets.GetValueOrDefault(code.Target) + 1;
			}
		}
		return start + (ulong)length;
	}

	/// <summary>
	/// Keeps the registers for the place that a jump leads to. If there is another jump to the same place, only what is the same in both
	/// is kept.
	/// </summary>
	/// <param name="jump">The jump.</param>
	/// <param name="skippedThere">What is known to be zero if the jump is taken.</param>
	private void TakeSnapshot(in Arm64Code jump, (int, long, bool)? skippedThere)
	{
		if (!jump.HasTarget || jump.Target <= jump.Address)
		{
			return;
		}
		ref Snapshot snapshot = ref CollectionsMarshal.GetValueRefOrAddDefault(snapshots, jump.Target, out bool exists);
		if (exists)
		{
			KeepSame(snapshot.Registers, registers);
			snapshot = new Snapshot(snapshot.Registers, snapshot.Skipped == skippedThere ? skippedThere : null, snapshot.LastStore == lastStore ? lastStore : null, snapshot.BitTest == bitTest ? bitTest : null, snapshot.Jumps + 1);
			return;
		}
		snapshot = new Snapshot([.. registers], skippedThere, lastStore, bitTest, 1);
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
		skipped = isReachedFromAbove && snapshot.Skipped != skipped ? null : snapshot.Skipped;
		lastStore = isReachedFromAbove && snapshot.LastStore != lastStore ? null : snapshot.LastStore;
		bitTest = isReachedFromAbove && snapshot.BitTest != bitTest ? null : snapshot.BitTest;
		for (int i = 0; i < RegisterCount; i++)
		{
			if (snapshot.Registers[i] == Different)
			{
				Set(i, default);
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
	/// Updates the registers after an ordinary instruction.
	/// </summary>
	private void Follow(in Arm64Code code)
	{
		switch (code.Operation)
		{
			case Arm64Operation.Hint or Arm64Operation.Prefetch or Arm64Operation.Barrier:
				return;
			case Arm64Operation.Address or Arm64Operation.PageAddress:
				Set(code.Rd, CreateAddress(code.Target));
				return;
			case Arm64Operation.AddImmediate when code.Is64Bit && !code.Has(29):
				long distance = code.Has(30) ? -(long)code.AddedImmediate : code.AddedImmediate;
				Set(code.Rd, Add(registers[code.Rn], distance));
				return;
			case Arm64Operation.Or when code is { Is64Bit: true, Rn: Arm64Code.StackPointerOrZero } && !code.Has(21) && code.Get(10, 6) == 0:
				if (code.Rm == Arm64Code.StackPointerOrZero)
				{
					Set(code.Rd, new Origin(OriginKind.Constant, 0, 0, 0));
				}
				else
				{
					registers[code.Rd] = registers[code.Rm];
				}
				return;
			case Arm64Operation.MoveZero or Arm64Operation.MoveInverted:
				Set(code.Rd, new Origin(OriginKind.Constant, 0, 0, 0));
				return;
			case Arm64Operation.Load or Arm64Operation.LoadSigned or Arm64Operation.Store or Arm64Operation.LoadPair or Arm64Operation.StorePair or Arm64Operation.LoadSignedPair:
				Access(code);
				return;
		}
		if (code.Operation is Arm64Operation.Unknown)
		{
			ForgetAll();
			return;
		}
		foreach (NativeRegister register in Arm64Registers.GetWritten(code))
		{
			Forget(register);
		}
	}

	/// <summary>
	/// Follows a load or a store.
	/// </summary>
	private void Access(in Arm64Code code)
	{
		bool isPair = code.Operation is Arm64Operation.LoadPair or Arm64Operation.StorePair or Arm64Operation.LoadSignedPair;
		bool isStore = code.Operation is Arm64Operation.Store or Arm64Operation.StorePair;
		int pointer = registers[code.Rn];
		Origin first = default;
		Origin second = default;
		if (code.Addressing is Arm64Addressing.Register)
		{
			lastStore = isStore ? null : lastStore;
		}
		else
		{
			long offset = code.Addressing is Arm64Addressing.PostIndexed ? 0 : code.Offset;
			first = AccessPlace(code, code.Rd, pointer, offset, isStore);
			second = isPair ? AccessPlace(code, code.Ra, pointer, offset + code.AccessSize, isStore) : default;
		}
		if (code.Addressing is Arm64Addressing.PreIndexed or Arm64Addressing.PostIndexed)
		{
			Set(code.Rn, Add(pointer, code.Offset));
		}
		if (isStore || code.IsVectorAccess)
		{
			return;
		}
		bool isWhole = code.AccessSize == PointerSize;
		SetUnlessZero(code.Rd, isWhole ? first : first.Kind is OriginKind.Load ? first with { Kind = OriginKind.Number, Address = (ulong)code.AccessSize } : default);
		if (isPair)
		{
			SetUnlessZero(code.Ra, isWhole ? second : default);
		}
	}

	/// <summary>
	/// Counts an access through a pointer that comes from a class, and remembers where the last reference was stored.
	/// </summary>
	/// <param name="code">The load or store.</param>
	/// <param name="moved">The number of the register that it moves.</param>
	/// <param name="pointer">The value with the address.</param>
	/// <param name="offset">The offset from there.</param>
	/// <param name="isStore">Whether it is a store.</param>
	/// <returns>What a load of the place gives.</returns>
	private Origin AccessPlace(in Arm64Code code, int moved, int pointer, long offset, bool isStore)
	{
		if (code.Rn == Arm64Code.StackPointerOrZero)
		{
			return default;
		}
		(int start, long distance) = GetLocation(pointer, offset);
		Origin origin = values[start];
		if (origin.Kind is OriginKind.Constant or OriginKind.SlotAddress && origin.Address != 0 && !isStore)
		{
			return LoadGlobal(unchecked(origin.Address + (ulong)distance), code.AccessSize);
		}
		if (origin.Kind is OriginKind.Load && values[origin.Base].Kind is OriginKind.Class && int.CreateSaturating(distance) is int near && near == distance)
		{
			GeneratedCodeCounts.Increase(Counts.StaticAccesses, new StaticAccess(values[origin.Base].Address, (int)origin.Offset, near, code.AccessSize));
		}
		if (!isStore && origin.Kind is OriginKind.Load && code.AccessSize == PointerSize && !code.IsVectorAccess && distance >= 0 && distance % PointerSize == 0)
		{
			CountTableAccess(origin);
		}
		if (isStore && code.AccessSize == PointerSize && !code.IsVectorAccess)
		{
			lastStore = (start, distance);
			if (moved != Arm64Code.StackPointerOrZero && values[registers[moved]] is { Kind: OriginKind.Load } stored && IsMethodSlot(values[stored.Base]))
			{
				GeneratedCodeCounts.Increase(Counts.VirtualMethodPointers, (int)stored.Offset);
			}
		}
		return new Origin(OriginKind.Load, 0, start, distance);
	}

	/// <summary>
	/// Counts the use of a table of pointers if the method has found it through its own <c>MethodInfo</c>.
	/// </summary>
	private void CountTableAccess(Origin table)
	{
		Origin container = values[table.Base];
		if (table.Offset is < 0 or > ushort.MaxValue || container.Offset is < 0 or > ushort.MaxValue)
		{
			return;
		}
		if (container.Kind is OriginKind.MethodInfo)
		{
			GeneratedCodeCounts.Increase(Counts.MethodContexts, (int)table.Offset);
		}
		else if (container.Kind is OriginKind.Load && values[container.Base].Kind is OriginKind.MethodInfo)
		{
			GeneratedCodeCounts.Increase(Counts.ClassContexts, new ClassContextAccess((int)container.Offset, (int)table.Offset));
		}
	}

	/// <summary>
	/// What a place in the image holds: a metadata slot, or a pointer to one that the loader has written.
	/// </summary>
	private Origin LoadGlobal(ulong address, int size)
	{
		if (size != PointerSize)
		{
			return default;
		}
		if (usages.Find(address) is { } usage)
		{
			return new Origin(usage.Kind is MetadataUsageKind.Class ? OriginKind.Class : OriginKind.OtherMetadata, address, 0, 0);
		}
		return image.TryReadPointer(address, out ulong target) ? CreateAddress(target) : default;
	}

	private Origin CreateAddress(ulong address)
	{
		return new Origin(usages.Find(address) is null ? OriginKind.Constant : OriginKind.SlotAddress, address, 0, 0);
	}

	/// <summary>
	/// The sum of a value and a number.
	/// </summary>
	private Origin Add(int value, long distance)
	{
		Origin origin = values[value];
		return origin.Kind is OriginKind.Constant or OriginKind.SlotAddress && origin.Address != 0
			? CreateAddress(unchecked(origin.Address + (ulong)distance))
			: new Origin(OriginKind.Address, 0, value, distance);
	}

	/// <summary>
	/// The number or pointer that a jump compares with zero, as the value that it was read from and the offset in it.
	/// </summary>
	private (int Value, long Offset, bool IsPointer)? FindTest(in Arm64Code jump, out bool isZeroIfTaken)
	{
		isZeroIfTaken = !jump.Has(24);
		if (jump.Operation is not Arm64Operation.JumpIfZero || jump.Rd == Arm64Code.StackPointerOrZero)
		{
			return null;
		}
		Origin origin = values[registers[jump.Rd]];
		return origin.Kind is OriginKind.Load && jump.Is64Bit ? (origin.Base, origin.Offset, true)
			: origin is { Kind: OriginKind.Number, Address: NumberSize } && !jump.Is64Bit ? (origin.Base, origin.Offset, false)
			: null;
	}

	/// <summary>
	/// The bit of a byte that a jump tests, as the value that it was read from and the number of the bit in it.
	/// </summary>
	private (int Value, long Bit)? FindBitTest(in Arm64Code jump)
	{
		if (jump.Operation is not Arm64Operation.JumpIfBit || jump.Rd == Arm64Code.StackPointerOrZero)
		{
			return null;
		}
		Origin origin = values[registers[jump.Rd]];
		int bit = jump.Get(19, 5);
		return origin is { Kind: OriginKind.Number, Address: 1 } && bit < 8 && !jump.Has(31) ? (origin.Base, origin.Offset * 8 + bit) : null;
	}

	private void CountCall(in Arm64Code code, ulong start, ulong end)
	{
		if (!code.HasTarget)
		{
			if (code.Operation is Arm64Operation.CallRegister or Arm64Operation.JumpToRegister)
			{
				CountVirtualCall(registers[code.Rn]);
			}
			return;
		}
		ulong target = code.Target;
		if (managed.Contains(target) || (code.FlowControl is not FlowControl.Call && target >= start && target < end))
		{
			return;
		}
		CallTargetUse use = Counts.GetCall(target);
		use.Calls++;
		int argument = registers[0];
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
		if (skipped is { } test && test.Value == argument && test.Offset is >= 0 and <= ushort.MaxValue)
		{
			GeneratedCodeCounts.Increase(test.IsPointer ? use.SkippedByPointer : use.SkippedByOffset, (int)test.Offset);
			if (bitTest is { } tested && tested.Value == argument)
			{
				GeneratedCodeCounts.Increase(use.TestedBits, (int)tested.Bit);
			}
			bool isMethod = origin.Kind is OriginKind.MethodInfo || IsMethodSlot(origin);
			if (test.IsPointer && isMethod)
			{
				GeneratedCodeCounts.Increase(use.SkippedByPointerOfMethod, (int)test.Offset);
			}
		}
	}

	/// <summary>
	/// Counts a call through a pointer that comes from the same structure as another argument.
	/// </summary>
	private void CountVirtualCall(int target)
	{
		Origin pointer = values[target];
		if (pointer.Kind is OriginKind.Load && IsGenericContext(values[pointer.Base]) && Array.IndexOf(registers, pointer.Base) >= 0)
		{
			// The function that calls a method of any type gets the pointer of the method besides, and is not the method itself.
			if (!registers.Any(r => values[r] is { Kind: OriginKind.Load } other && other.Base == pointer.Base && other.Offset != pointer.Offset))
			{
				GeneratedCodeCounts.Increase(Counts.MethodPointers, (int)pointer.Offset);
			}
			return;
		}
		if (pointer.Kind is OriginKind.Load && values[pointer.Base].Kind is OriginKind.FoundMethod && Array.IndexOf(registers, pointer.Base) >= 0)
		{
			GeneratedCodeCounts.Increase(Counts.VirtualMethodPointers, (int)pointer.Offset);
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
				GeneratedCodeCounts.Increase(Counts.VirtualEntries, (int)pointer.Offset);
				GeneratedCodeCounts.Increase(Counts.VirtualMethodDistances, (int)(other.Offset - pointer.Offset));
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

	private void ForgetAll()
	{
		for (int i = 0; i < RegisterCount; i++)
		{
			Set(i, default);
		}
		lastStore = null;
		skipped = null;
		bitTest = null;
	}

	private void ForgetAfterCall()
	{
		for (int i = 0; i < RegisterCount - 1; i++)
		{
			if (i is < FirstPreserved or > LastPreserved)
			{
				Set(i, default);
			}
		}
		lastStore = null;
		skipped = null;
		bitTest = null;
	}

	private void Forget(NativeRegister register)
	{
		if (!register.IsVector)
		{
			Set(register.Index, default);
		}
	}

	private void SetUnlessZero(int register, Origin origin)
	{
		if (register != Arm64Code.StackPointerOrZero)
		{
			Set(register, origin);
		}
	}

	private void Set(int register, Origin origin)
	{
		values.Add(origin);
		registers[register] = values.Count - 1;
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
		/// <summary>Fewer bytes read at an offset from another value.</summary>
		Number,
		/// <summary>An offset from another value.</summary>
		Address,
	}

	/// <summary>
	/// Where a value comes from.
	/// </summary>
	/// <param name="Kind">What it is.</param>
	/// <param name="Address">The metadata slot, or the address in the image, or 0 for a constant number, or the bytes of a <see cref="OriginKind.Number"/>.</param>
	/// <param name="Base">The number of the other value.</param>
	/// <param name="Offset">The offset from the other value.</param>
	private readonly record struct Origin(OriginKind Kind, ulong Address, int Base, long Offset);

	/// <summary>
	/// What is known at a jump.
	/// </summary>
	/// <param name="Registers">The number of the value in each register, or <see cref="Different"/>.</param>
	/// <param name="Skipped">What is zero there.</param>
	/// <param name="LastStore">The last store before the jump.</param>
	/// <param name="BitTest">The last test of a single bit before the jump.</param>
	/// <param name="Jumps">The number of jumps that were seen.</param>
	private readonly record struct Snapshot(int[] Registers, (int, long, bool)? Skipped, (int, long)? LastStore, (int, long)? BitTest, int Jumps);
}
