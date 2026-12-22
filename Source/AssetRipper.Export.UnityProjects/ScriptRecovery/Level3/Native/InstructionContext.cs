using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using Iced.Intel;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// One instruction with the state it changes, and access to its operands.
/// </summary>
internal sealed class InstructionContext
{
	private readonly INativeMemory memory;
	private readonly Instruction instruction;

	/// <summary>
	/// The factory of the method.
	/// </summary>
	public TermFactory Terms { get; }

	/// <summary>
	/// The state, before the instruction and, once its semantics have run, after it.
	/// </summary>
	public NativeState State { get; }

	/// <summary>
	/// The instruction.
	/// </summary>
	public ref readonly Instruction Instruction => ref instruction;

	public InstructionContext(TermFactory terms, NativeState state, INativeMemory memory, in Instruction instruction)
	{
		Terms = terms;
		State = state;
		this.memory = memory;
		this.instruction = instruction;
	}

	/// <summary>
	/// The number of bits of an operand. An immediate has the width of the first operand.
	/// </summary>
	public int GetWidth(int operand)
	{
		return instruction.GetOpKind(operand) switch
		{
			OpKind.Register => instruction.GetOpRegister(operand).GetSize() * 8,
			OpKind.Memory => instruction.MemorySize.GetSize() * 8,
			_ when operand > 0 => GetWidth(0),
			_ => 64,
		};
	}

	/// <summary>
	/// The value of an operand.
	/// </summary>
	public Term Read(int operand)
	{
		return instruction.GetOpKind(operand) switch
		{
			OpKind.Register => State.Read(instruction.GetOpRegister(operand)),
			OpKind.Memory => Load(GetWidth(operand)),
			_ => Terms.Constant(instruction.GetImmediate(operand), GetWidth(operand)),
		};
	}

	/// <summary>
	/// The lowest bits of a vector register, or a value of that width in memory.
	/// </summary>
	public Term Read(int operand, int width)
	{
		return instruction.GetOpKind(operand) is OpKind.Memory ? Load(width) : Terms.Truncate(Read(operand), width);
	}

	/// <summary>
	/// Sets an operand, which is a register or a place in memory.
	/// </summary>
	public void Write(int operand, Term value)
	{
		if (instruction.GetOpKind(operand) is OpKind.Memory)
		{
			memory.Store(State, instruction.IP, GetAddress(), value);
		}
		else
		{
			State.Write(instruction.GetOpRegister(operand), value);
		}
	}

	/// <summary>
	/// Sets the lowest bits of a vector register and keeps the others.
	/// </summary>
	public void WriteLow(int operand, Term value)
	{
		Term old = Read(operand);
		Write(operand, value.Width == old.Width ? value : Terms.Concat(Terms.Extract(old, value.Width, old.Width - value.Width), value));
	}

	/// <summary>
	/// The address of the memory operand.
	/// </summary>
	public Term GetAddress()
	{
		if (instruction.SegmentPrefix is Register.FS or Register.GS)
		{
			throw new StubException(StubReason.UnsupportedInstruction, "thread-local memory");
		}
		if (instruction.IsIPRelativeMemoryOperand)
		{
			return Terms.Runtime(new RuntimeValue(RuntimeValueKind.ImageAddress, null, instruction.IPRelativeMemoryAddress), 64);
		}
		Term address = Terms.Constant(instruction.MemoryDisplacement64, 64);
		if (instruction.MemoryBase is not Register.None)
		{
			address = Terms.Add(address, ReadAddressRegister(instruction.MemoryBase));
		}
		if (instruction.MemoryIndex is not Register.None)
		{
			address = Terms.Add(address, Terms.Scale(ReadAddressRegister(instruction.MemoryIndex), (UInt128)(uint)instruction.MemoryIndexScale));
		}
		return address;
	}

	/// <summary>
	/// Puts a value on the stack.
	/// </summary>
	public void Push(Term value)
	{
		Term address = Terms.Subtract(State.Read(Register.RSP), Terms.Constant((UInt128)(value.Width / 8), 64));
		State.Write(Register.RSP, address);
		memory.Store(State, instruction.IP, address, value);
	}

	/// <summary>
	/// Takes 64 bits from the stack.
	/// </summary>
	public Term Pop()
	{
		Term address = State.Read(Register.RSP);
		Term value = memory.Load(State, instruction.IP, address, 64);
		State.Write(Register.RSP, Terms.Add(address, Terms.Constant(8, 64)));
		return value;
	}

	/// <summary>
	/// Refuses the instruction.
	/// </summary>
	public StubException Unsupported()
	{
		return new StubException(StubReason.UnsupportedInstruction, instruction.Mnemonic.ToString());
	}

	private Term Load(int width)
	{
		return memory.Load(State, instruction.IP, GetAddress(), width);
	}

	private Term ReadAddressRegister(Register register)
	{
		return register.IsGPR64() ? State.Read(register) : throw new StubException(StubReason.UnsupportedInstruction, "32-bit address");
	}
}
