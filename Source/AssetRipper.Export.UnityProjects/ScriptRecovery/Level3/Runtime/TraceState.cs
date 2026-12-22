using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using Iced.Intel;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

/// <summary>
/// The registers, the stack and the past of one path in a <see cref="NativeTracer"/>.
/// </summary>
internal sealed class TraceState
{
	private const int RegisterCount = 16;
	private readonly RegisterValue[] general;
	private readonly RegisterValue[] vectors;
	private readonly Dictionary<long, Term> stack;
	private readonly NativePlatform platform;
	private int version;
	private bool isStackShared;

	/// <summary>
	/// A bit for each general register that still has the value from the entry and for which there is no term yet.
	/// </summary>
	private int entryRegisters = (1 << RegisterCount) - 1;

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
	/// Whether the stack pointer is where it was on entry, which it is at a return and at a jump to another function.
	/// </summary>
	public bool IsStackBalanced => Get(Register.RSP) == Terms.StackPointer();

	public TraceState(TermFactory terms, ulong position, NativePlatform platform)
	{
		this.platform = platform;
		Terms = terms;
		Position = position;
		general = new RegisterValue[RegisterCount];
		SetFull(Register.RSP - Register.RAX, new RegisterValue(terms.StackPointer()));
		vectors = new RegisterValue[RegisterCount];
		for (int i = 0; i < RegisterCount; i++)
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
		return new NativePath([.. Events], end, end is NativePathEnd.Returns ? Get(Register.RAX) : null);
	}

	/// <summary>
	/// The value of a register of any size.
	/// </summary>
	public Term Get(Register register)
	{
		if (register.IsXMM())
		{
			int number = register - Register.XMM0;
			return number < RegisterCount ? vectors[number].Get(Terms, 128) : Terms.Undefined(128);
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
	/// Sets a register of any size. Writing 32 bits clears the upper half, and writing fewer keeps the rest.
	/// </summary>
	public void Set(Register register, Term value)
	{
		if (register.IsVectorRegister())
		{
			int number = register.GetFullRegister().GetNumber();
			if (number < RegisterCount)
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
	/// Reads memory.
	/// </summary>
	public Term Load(Term address, int size)
	{
		if (TryGetStackOffset(address, out long offset))
		{
			return LoadFromStack(offset, size);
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
			stack.Clear();
		}
		else if (platform is NativePlatform.Windows && TryGetStackOffset(Get(Register.RSP), out long top))
		{
			// The called function may use the space for its first four arguments.
			foreach (long offset in stack.Keys.Where(k => k >= top && k < top + 32).ToArray())
			{
				stack.Remove(offset);
			}
		}
		for (int i = 0; i < RegisterCount; i++)
		{
			Register register = Register.RAX + i;
			bool isPreserved = register is Register.RBX or Register.RBP or Register.RSP or (>= Register.R12 and <= Register.R15)
				|| (platform is NativePlatform.Windows && register is Register.RSI or Register.RDI);
			if (!isPreserved)
			{
				SetFull(i, new RegisterValue(Terms));
			}
			vectors[i] = new RegisterValue(Terms);
		}
		Comparison = null;
	}

	private Term GetFull(int index)
	{
		if ((entryRegisters & (1 << index)) != 0)
		{
			SetFull(index, new RegisterValue(Terms.Runtime(new EntryRegister(Register.RAX + index), 64)));
		}
		return general[index].Get(Terms, 64);
	}

	private void SetFull(int index, RegisterValue value)
	{
		general[index] = value;
		entryRegisters &= ~(1 << index);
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
