using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using Iced.Intel;
using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Runtime.InteropServices;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// The code of an <c>extern</c> method of the class library, which the linker can put in the place of a call.
/// </summary>
/// <remarks>
/// With link-time optimization, the C++ code of the runtime gets into generated code. C# has no words for what it does, and it can have
/// a handler of its own, which frees memory if a constructor fails. But the function is also in the binary as a whole, and a copy has
/// exactly its instructions. Only the register with <c>this</c> and the place of a variable can be others. So a copy becomes a call again
/// before anybody looks at the code. What the handler does then happens inside of the call.
/// </remarks>
internal sealed class X86InternalCall
{
	private const int MaximumCleanupLength = 0x40;
	private const int CallLength = 5;

	private static readonly ImmutableArray<Register> PreservedRegisters = [Register.RBX, Register.RBP, Register.RSI, Register.RDI, Register.R12, Register.R13, Register.R14, Register.R15];

	private readonly INativeImage image;
	private readonly ImmutableArray<Instruction> instructions;
	private readonly ImmutableArray<Instruction> cleanup;
	private readonly Register self;
	private readonly ulong variable;

	/// <summary>
	/// The address of the function.
	/// </summary>
	public ulong Address { get; }

	private X86InternalCall(INativeImage image, ulong address, ImmutableArray<Instruction> instructions, Register self, ulong variable, ImmutableArray<Instruction> cleanup)
	{
		this.image = image;
		Address = address;
		this.instructions = instructions;
		this.self = self;
		this.variable = variable;
		this.cleanup = cleanup;
	}

	/// <summary>
	/// Reads the function, or returns null if it does not have the form that can be recognized: it keeps <c>this</c> in a register, runs
	/// some instructions one after the other, and returns nothing.
	/// </summary>
	/// <param name="image">The image.</param>
	/// <param name="unwindTable">Where the functions of the image start and end.</param>
	/// <param name="limits">What the engine may read at most.</param>
	/// <param name="address">The address of the function.</param>
	public static X86InternalCall? Read(INativeImage image, IUnwindTable unwindTable, EngineLimits limits, ulong address)
	{
		new FunctionReader(image, unwindTable, limits).Read(address, out MethodCode? code, out bool hasHandler);
		if (code is not { Processor: NativeProcessor.X64, IsExact: true, Bytes: [{ } bytes] } || image.Platform is not NativePlatform.Windows || !hasHandler
			|| unwindTable.Find(address, out UnwindEntry? entry) is not UnwindLookup.Found
			|| WindowsHandlerTable.ReadData(image, entry!, out _) is not { Blocks.IsEmpty: true, Unwinds: [{ Next: -1, HasAction: true } unwind] })
		{
			return null;
		}
		Instruction[] all = Decode(bytes, address);
		if (all is not [{ Code: Code.Push_r64 } push, { Code: Code.Sub_rm64_imm8, Op0Register: Register.RSP } enter, { Mnemonic: Mnemonic.Mov, Op0Kind: OpKind.Register, Op1Kind: OpKind.Register, Op1Register: Register.RCX } load,
				.. { Length: > 0 } inner, { Code: Code.Add_rm64_imm8, Op0Register: Register.RSP } leave, { Code: Code.Pop_r64 } pop, { Code: Code.Retnq }]
			|| push.Op0Register != load.Op0Register || pop.Op0Register != load.Op0Register || enter.Immediate8 != leave.Immediate8 || !PreservedRegisters.Contains(load.Op0Register))
		{
			return null;
		}
		Instruction[] variables = [.. inner.Where(IsVariable)];
		ImmutableArray<Instruction> cleanup = ReadCleanup(image, unwind.Action);
		return variables is [{ Code: Code.Mov_rm64_r64, Op1Register: Register.RAX } variable] && !cleanup.IsEmpty
			&& inner.All(i => i.FlowControl is FlowControl.Next or FlowControl.Call && (i.Op0Kind is not OpKind.Register || i.Op0Register != load.Op0Register))
			&& inner.Count(i => IsLoadOfThis(i, load.Op0Register)) == 1
				? new X86InternalCall(image, address, [.. inner], load.Op0Register, variable.MemoryDisplacement64, cleanup)
				: null;
	}

	/// <summary>
	/// Finds the copies in a function. There are none if something could jump into the middle of one.
	/// </summary>
	public ImmutableArray<InternalCallCopy> Find(MethodCode code)
	{
		if (code.Address == Address || code.Processor is not NativeProcessor.X64 || !code.Bytes.Any(MayContain))
		{
			return [];
		}
		List<InternalCallCopy> result = [];
		List<ulong> targets = [];
		for (int i = 0; i < code.Ranges.Length; i++)
		{
			Instruction[] all = Decode(code.Bytes[i], code.Ranges[i].Start);
			for (int j = 0; j < all.Length; j++)
			{
				if (all[j].FlowControl is FlowControl.IndirectBranch)
				{
					return [];
				}
				if (all[j].Op0Kind is OpKind.NearBranch64 && all[j].FlowControl is not FlowControl.Call)
				{
					targets.Add(all[j].NearBranchTarget);
				}
				if (Match(all.AsSpan(j), code.Bytes[i].AsSpan()[(int)(all[j].IP - code.Ranges[i].Start)..]) is { } copy)
				{
					result.Add(copy);
				}
			}
		}
		return targets.Any(t => result.Any(c => t > c.Range.Start && t < c.Range.End)) ? [] : [.. result];
	}

	/// <summary>
	/// Whether the code that runs when an exception leaves a copy is that of the function.
	/// </summary>
	/// <param name="action">The address of the code.</param>
	/// <param name="copy">The copy.</param>
	public bool IsCleanup(ulong action, InternalCallCopy copy)
	{
		ImmutableArray<Instruction> found = ReadCleanup(image, action);
		// This code gets the stack pointer of the function in another register.
		return found.Length == cleanup.Length && found.Zip(cleanup).All(p => IsSame(p.Second, p.First, Register.RBP, Register.RBP, Register.RBP, copy.Variable));
	}

	/// <summary>
	/// The bytes of a function in which each copy is a call.
	/// </summary>
	public static ImmutableArray<ImmutableArray<byte>> Replace(MethodCode code, ImmutableArray<InternalCallCopy> copies)
	{
		byte[][] result = [.. code.Bytes.Select(b => b.ToArray())];
		foreach (InternalCallCopy copy in copies)
		{
			int part = code.Ranges.IndexOf(code.Ranges.First(r => r.Contains(copy.Range.Start)));
			copy.Bytes.CopyTo(result[part], (int)(copy.Range.Start - code.Ranges[part].Start));
		}
		return [.. result.Select(ImmutableCollectionsMarshal.AsImmutableArray)];
	}

	private bool MayContain(ImmutableArray<byte> bytes)
	{
		Span<byte> first = stackalloc byte[sizeof(uint)];
		BinaryPrimitives.WriteUInt32LittleEndian(first, instructions[0].Immediate32);
		return instructions[0].Code is not Code.Mov_r32_imm32 || bytes.AsSpan().IndexOf(first) >= 0;
	}

	/// <summary>
	/// Compares the instructions at a place with those of the function.
	/// </summary>
	private InternalCallCopy? Match(ReadOnlySpan<Instruction> code, ReadOnlySpan<byte> bytes)
	{
		if (code.Length < instructions.Length || code[0].Code != instructions[0].Code)
		{
			return null;
		}
		code = code[..instructions.Length];
		Instruction store = default;
		Instruction load = default;
		for (int i = 0; i < code.Length; i++)
		{
			if (code[i].Code != instructions[i].Code)
			{
				return null;
			}
			store = IsVariable(instructions[i]) ? code[i] : store;
			load = IsLoadOfThis(instructions[i], self) ? code[i] : load;
		}
		Register register = load.Op1Register;
		for (int i = 0; i < code.Length; i++)
		{
			if (!PreservedRegisters.Contains(register) || !IsSame(instructions[i], code[i], self, register, Register.RSP, store.MemoryDisplacement64))
			{
				return null;
			}
		}
		ulong start = code[0].IP;
		CodeRange range = new(start, (uint)(code[^1].NextIP - start));
		return Assemble(range, bytes.Slice((int)(load.IP - start), load.Length), bytes.Slice((int)(store.IP - start), store.Length)) is { } call
			? new InternalCallCopy(this, range, GetCalls(code), store.MemoryDisplacement64, call)
			: null;
	}

	/// <summary>
	/// Makes the instructions that take the place of a copy: they load <c>this</c>, call the function, and write to the variable. What it
	/// contains then is not known, like all that a call leaves in registers.
	/// </summary>
	private ImmutableArray<byte>? Assemble(CodeRange range, ReadOnlySpan<byte> load, ReadOnlySpan<byte> store)
	{
		byte[] result = new byte[range.Length];
		int end = load.Length + CallLength;
		long distance = unchecked((long)(Address - (range.Start + (ulong)end)));
		if (end + store.Length > result.Length || distance != (int)distance)
		{
			return null;
		}
		result.AsSpan().Fill(0x90);
		load.CopyTo(result);
		result[load.Length] = 0xE8;
		BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(load.Length + 1), (int)distance);
		store.CopyTo(result.AsSpan(end));
		return ImmutableCollectionsMarshal.AsImmutableArray(result);
	}

	/// <summary>
	/// Whether two instructions do the same, if one register and one variable on the stack have other places.
	/// </summary>
	/// <param name="expected">The instruction of the function.</param>
	/// <param name="actual">The other one.</param>
	/// <param name="expectedSelf">The register in the function.</param>
	/// <param name="actualSelf">The register in the other code.</param>
	/// <param name="stack">The register to which the place of the variable is relative on both sides.</param>
	/// <param name="actualVariable">The place of the variable in the other code.</param>
	private bool IsSame(Instruction expected, Instruction actual, Register expectedSelf, Register actualSelf, Register stack, ulong actualVariable)
	{
		if (expected.Code != actual.Code || expected.OpCount != actual.OpCount || expected.HasLockPrefix != actual.HasLockPrefix || expected.SegmentPrefix != actual.SegmentPrefix)
		{
			return false;
		}
		for (int i = 0; i < expected.OpCount; i++)
		{
			OpKind kind = expected.GetOpKind(i);
			bool isSame = kind == actual.GetOpKind(i) && kind switch
			{
				OpKind.Register => IsSameRegister(expected.GetOpRegister(i), actual.GetOpRegister(i)),
				OpKind.NearBranch64 => expected.NearBranchTarget == actual.NearBranchTarget,
				OpKind.Memory => IsSameMemory(),
				OpKind.Immediate8 or OpKind.Immediate8to32 or OpKind.Immediate8to64 or OpKind.Immediate32 or OpKind.Immediate32to64 or OpKind.Immediate64 => expected.GetImmediate(i) == actual.GetImmediate(i),
				_ => false,
			};
			if (!isSame)
			{
				return false;
			}
		}
		return true;

		bool IsSameRegister(Register a, Register b)
		{
			// A part of the register would need another part of the other one.
			return a == expectedSelf ? b == actualSelf : a == b && a.GetFullRegister() != expectedSelf && b.GetFullRegister() != actualSelf;
		}

		bool IsSameMemory()
		{
			if (expected.MemoryIndex is not Register.None || actual.MemoryIndex is not Register.None)
			{
				return false;
			}
			return expected.MemoryBase == stack && expected.MemoryDisplacement64 == variable
				? actual.MemoryBase == stack && actual.MemoryDisplacement64 == actualVariable
				: IsSameRegister(expected.MemoryBase, actual.MemoryBase) && expected.MemoryDisplacement64 == actual.MemoryDisplacement64;
		}
	}

	private static bool IsVariable(Instruction instruction)
	{
		return Enumerable.Range(0, instruction.OpCount).Any(i => instruction.GetOpKind(i) is OpKind.Memory) && instruction.MemoryBase is Register.RSP;
	}

	private static bool IsLoadOfThis(Instruction instruction, Register self)
	{
		return instruction.Mnemonic is Mnemonic.Mov && instruction.Op0Kind is OpKind.Register && instruction.Op0Register is Register.RCX && instruction.Op1Kind is OpKind.Register && instruction.Op1Register == self;
	}

	private static ImmutableArray<CodeRange> GetCalls(ReadOnlySpan<Instruction> code)
	{
		ImmutableArray<CodeRange>.Builder result = ImmutableArray.CreateBuilder<CodeRange>();
		foreach (ref readonly Instruction instruction in code)
		{
			if (instruction.FlowControl is FlowControl.Call)
			{
				result.Add(new CodeRange(instruction.IP, (uint)instruction.Length));
			}
		}
		return result.ToImmutable();
	}

	/// <summary>
	/// Reads the code that runs when an exception leaves a state, or returns nothing if it is too long.
	/// </summary>
	private static ImmutableArray<Instruction> ReadCleanup(INativeImage image, ulong address)
	{
		Instruction[] all = Decode([.. image.ReadAvailable(address, MaximumCleanupLength)], address);
		int end = Array.FindIndex(all, i => i.FlowControl is not (FlowControl.Next or FlowControl.Call));
		return end > 0 && all[end].Code is Code.Retnq ? [.. all[..(end + 1)]] : [];
	}

	/// <summary>
	/// Decodes everything up to the first bytes that are no instruction.
	/// </summary>
	private static Instruction[] Decode(ImmutableArray<byte> bytes, ulong address)
	{
		Decoder decoder = Decoder.Create(64, new ByteArrayCodeReader(ImmutableCollectionsMarshal.AsArray(bytes) ?? []), address);
		List<Instruction> result = [];
		while (decoder.IP < address + (ulong)bytes.Length)
		{
			decoder.Decode(out Instruction instruction);
			if (instruction.IsInvalid)
			{
				break;
			}
			result.Add(instruction);
		}
		return [.. result];
	}
}
