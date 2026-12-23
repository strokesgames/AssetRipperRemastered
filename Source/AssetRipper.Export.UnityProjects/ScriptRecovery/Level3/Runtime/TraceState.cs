using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using Iced.Intel;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

/// <summary>
/// The registers, the stack and the past of one path in a <see cref="NativeTracer"/>.
/// </summary>
internal sealed class TraceState
{
	private readonly RegisterValue[] general;
	private readonly RegisterValue[] vectors;
	private readonly Dictionary<long, Term> stack;
	private readonly NativePlatform platform;
	private readonly INativeImage? image;
	private int version;
	private bool isStackShared;

	/// <summary>
	/// A bit for each general register that still has the value from the entry and for which there is no term yet.
	/// </summary>
	private long entryRegisters;

	/// <summary>
	/// The registers of the processor.
	/// </summary>
	public RegisterFile Registers { get; }

	/// <summary>
	/// The factory of all terms of the function.
	/// </summary>
	public TermFactory Terms { get; }

	/// <summary>
	/// What happened so far.
	/// </summary>
	public List<NativeEvent> Events { get; }

	/// <summary>
	/// The starts of the runs that the path has been to.
	/// </summary>
	public HashSet<ulong> Visited { get; }

	/// <summary>
	/// The address of the next instruction.
	/// </summary>
	public ulong Position { get; set; }

	/// <summary>
	/// The operands of the last instruction that set the flags. The flags are those of the first minus the second.
	/// </summary>
	public (Term Left, Term Right)? Comparison { get; set; }

	/// <summary>
	/// The flags of ARM64, or null if they are not known. Those of x86-64 are in <see cref="Comparison"/>.
	/// </summary>
	public NativeFlags? Flags { get; set; }

	/// <summary>
	/// Whether the stack pointer is where it was on entry, which it is at a return and at a jump to another function. If the address to
	/// return to is in a register, it has to be there again too.
	/// </summary>
	public bool IsStackBalanced => Get(Registers.StackPointer) == Terms.StackPointer()
		&& (Registers.ReturnAddress is not { } register || NativeFunctionTrace.IsEntry(Get(register), register));

	/// <param name="terms">The factory of the function.</param>
	/// <param name="position">The address of the first instruction.</param>
	/// <param name="platform">The platform.</param>
	/// <param name="image">The image, for pointers that the loader has written into it.</param>
	public TraceState(TermFactory terms, ulong position, NativePlatform platform, INativeImage? image = null)
	{
		this.platform = platform;
		this.image = image;
		Registers = platform.GetProcessor() is NativeProcessor.Arm64 ? RegisterFile.Arm64 : RegisterFile.X64;
		entryRegisters = (1L << Registers.GeneralCount) - 1;
		Terms = terms;
		Position = position;
		general = new RegisterValue[Registers.GeneralCount];
		SetFull(Registers.StackPointer.Index, new RegisterValue(terms.StackPointer()));
		vectors = new RegisterValue[Registers.VectorCount];
		for (int i = 0; i < vectors.Length; i++)
		{
			vectors[i] = new RegisterValue(terms);
		}
		stack = [];
		Events = [];
		Visited = [];
	}

	private TraceState(TraceState other)
	{
		platform = other.platform;
		image = other.image;
		Registers = other.Registers;
		Terms = other.Terms;
		Position = other.Position;
		general = [.. other.general];
		vectors = [.. other.vectors];
		entryRegisters = other.entryRegisters;
		stack = new Dictionary<long, Term>(other.stack);
		version = other.version;
		isStackShared = other.isStackShared;
		Events = [.. other.Events];
		Visited = [.. other.Visited];
		Comparison = other.Comparison;
		Flags = other.Flags;
	}

	/// <summary>
	/// A copy that goes on independently.
	/// </summary>
	public TraceState Clone()
	{
		return new TraceState(this);
	}

	/// <summary>
	/// The path, which ends here.
	/// </summary>
	public NativePath Finish(NativePathEnd end)
	{
		return new NativePath([.. Events], end, end is NativePathEnd.Returns ? Get(Registers.Result) : null);
	}

	/// <summary>
	/// The value of a whole register.
	/// </summary>
	public Term Get(NativeRegister register)
	{
		return register.IsVector ? vectors[register.Index].Get(Terms, 128) : GetFull(register.Index);
	}

	/// <summary>
	/// Sets a whole register.
	/// </summary>
	public void Set(NativeRegister register, Term value)
	{
		if (register.IsVector)
		{
			vectors[register.Index] = new RegisterValue(value);
		}
		else
		{
			SetFull(register.Index, new RegisterValue(value));
		}
	}

	/// <summary>
	/// Makes a register undefined.
	/// </summary>
	public void Forget(NativeRegister register)
	{
		if (register.IsVector)
		{
			vectors[register.Index] = new RegisterValue(Terms);
		}
		else
		{
			SetFull(register.Index, new RegisterValue(Terms));
		}
	}

	/// <summary>
	/// The value of a register of x86-64 of any size.
	/// </summary>
	public Term Get(Register register)
	{
		if (register.IsXMM())
		{
			int number = register - Register.XMM0;
			return number < vectors.Length ? vectors[number].Get(Terms, 128) : Terms.Undefined(128);
		}
		if (!register.IsGPR())
		{
			return Terms.Undefined(int.Max(register.GetSize(), 1) * 8);
		}
		Term full = GetFull(register.GetFullRegister() - Register.RAX);
		return register.GetSize() == 8
			? full
			: register is Register.AH or Register.BH or Register.CH or Register.DH
				? Terms.Extract(full, 8, 8)
				: Terms.Truncate(full, register.GetSize() * 8);
	}

	/// <summary>
	/// Sets a register of x86-64 of any size. Writing 32 bits clears the upper half, and writing fewer keeps the rest.
	/// </summary>
	public void Set(Register register, Term value)
	{
		if (register.IsVectorRegister())
		{
			int number = register.GetFullRegister().GetNumber();
			if (number < vectors.Length)
			{
				vectors[number] = value.Width == 128 ? new RegisterValue(value) : new RegisterValue(Terms);
			}
			return;
		}
		if (!register.IsGPR())
		{
			return;
		}
		int index = register.GetFullRegister() - Register.RAX;
		SetFull(index, new RegisterValue(value.Width switch
		{
			64 => value,
			32 => Terms.ZeroExtend(value, 64),
			8 when register is Register.AH or Register.BH or Register.CH or Register.DH
				=> Terms.Concat(Terms.Extract(GetFull(index), 16, 48), value, Terms.Truncate(GetFull(index), 8)),
			_ => Terms.Concat(Terms.Extract(GetFull(index), value.Width, 64 - value.Width), value),
		}));
	}

	/// <summary>
	/// The pointer at an address in the function's own stack frame or in the space for its arguments, or null if the address leads somewhere else.
	/// </summary>
	public Term? FindOwn(Term address)
	{
		return TryGetStackOffset(address, out long offset) && (offset < 0 || IsHomeSpace(offset, 8)) ? LoadFromStack(offset, 8) : null;
	}

	/// <summary>
	/// Reads memory.
	/// </summary>
	public Term Load(Term address, int size)
	{
		if (TryGetStackOffset(address, out long offset))
		{
			return LoadFromStack(offset, size);
		}
		if (address.IsConstant && size == 8 && image is not null && image.TryReadPointer((ulong)address.Value, out ulong target))
		{
			return Terms.Constant(target, 64);
		}
		return address.Contains(TermContents.StackAddress | TermContents.Undefined)
			? Terms.Undefined(size * 8)
			: Terms.Runtime(new LoadedValue(address, size, version), size * 8);
	}

	/// <summary>
	/// Writes memory.
	/// </summary>
	public void Store(Term address, Term value)
	{
		int size = value.Width / 8;
		if (TryGetStackOffset(address, out long offset))
		{
			foreach (long other in stack.Keys.Where(k => k < offset + size && offset < k + stack[k].Width / 8).ToArray())
			{
				stack.Remove(other);
			}
			stack.Add(offset, value);
			if (offset < 0 || IsHomeSpace(offset, size))
			{
				return;
			}
		}
		version++;
		isStackShared |= value.Contains(TermContents.StackAddress);
		Events.Add(new NativeStore(address, size, value));
	}

	/// <summary>
	/// Forgets everything that another function can change.
	/// </summary>
	public void LeaveForCall(ImmutableArray<Term> arguments)
	{
		version++;
		isStackShared |= arguments.Any(a => a.Contains(TermContents.StackAddress));
		if (isStackShared)
		{
			// No function changes the place where its caller keeps the address to return to.
			foreach (long offset in stack.Keys.Where(k => !IsReturnAddress(stack[k])).ToArray())
			{
				stack.Remove(offset);
			}
		}
		else if (platform is NativePlatform.Windows && TryGetStackOffset(Get(Registers.StackPointer), out long top))
		{
			// The called function may use the space for its first four arguments.
			foreach (long offset in stack.Keys.Where(k => k >= top && k < top + 32).ToArray())
			{
				stack.Remove(offset);
			}
		}
		foreach (NativeRegister register in Registers.All)
		{
			// The numbers in vector registers never matter to a proof.
			if (register.IsVector || !IsPreserved(register))
			{
				Forget(register);
			}
		}
		Comparison = null;
		Flags = null;
	}

	private bool IsReturnAddress(Term value)
	{
		return Registers.ReturnAddress is { } register && NativeFunctionTrace.IsEntry(value, register);
	}

	private bool IsPreserved(NativeRegister register)
	{
		return register == Registers.StackPointer || platform switch
		{
			NativePlatform.Arm64 => register.Index is >= 19 and <= 29,
			NativePlatform.Windows => (Register.RAX + register.Index) is Register.RBX or Register.RBP or Register.RSI or Register.RDI or (>= Register.R12 and <= Register.R15),
			_ => (Register.RAX + register.Index) is Register.RBX or Register.RBP or (>= Register.R12 and <= Register.R15),
		};
	}

	private Term GetFull(int index)
	{
		if ((entryRegisters & (1L << index)) != 0)
		{
			SetFull(index, new RegisterValue(Terms.Runtime(new EntryRegister(NativeRegister.General(index)), 64)));
		}
		return general[index].Get(Terms, 64);
	}

	private void SetFull(int index, RegisterValue value)
	{
		general[index] = value;
		entryRegisters &= ~(1L << index);
	}

	private Term LoadFromStack(long offset, int size)
	{
		foreach ((long start, Term value) in stack)
		{
			if (offset >= start && offset + size <= start + value.Width / 8)
			{
				return Terms.Extract(value, (int)(offset - start) * 8, size * 8);
			}
		}
		return Terms.Undefined(size * 8);
	}

	private bool IsHomeSpace(long offset, int size)
	{
		return platform is NativePlatform.Windows && offset >= 8 && offset + size <= 40;
	}

	private bool TryGetStackOffset(Term address, out long offset)
	{
		return NativeFunctionTrace.TryGetOffset(address, out Term? start, out offset) && start == Terms.StackPointer();
	}
}
