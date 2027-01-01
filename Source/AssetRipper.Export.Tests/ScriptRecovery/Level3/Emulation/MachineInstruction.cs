using Iced.Intel;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emulation;

/// <summary>
/// A decoded machine instruction with the code that does what it says.
/// </summary>
internal sealed class MachineInstruction
{
	/// <summary>
	/// The address.
	/// </summary>
	public ulong Address { get; }

	/// <summary>
	/// The address of the next instruction.
	/// </summary>
	public ulong Next { get; }

	/// <summary>
	/// The name.
	/// </summary>
	public Mnemonic Mnemonic { get; }

	/// <summary>
	/// The condition of a jump, a conditional move or a set instruction.
	/// </summary>
	public ConditionCode Condition { get; }

	/// <summary>
	/// Whether it is repeated as often as a register says.
	/// </summary>
	public bool IsRepeated { get; }

	/// <summary>
	/// The first operand, which most instructions change.
	/// </summary>
	public MachineOperand First { get; }

	/// <summary>
	/// The second operand.
	/// </summary>
	public MachineOperand Second { get; }

	/// <summary>
	/// The third operand.
	/// </summary>
	public MachineOperand Third { get; }

	/// <summary>
	/// Whether the next instruction can be another one than the one behind it.
	/// </summary>
	public bool EndsBlock { get; }

	/// <summary>
	/// Does what the instruction says.
	/// </summary>
	public Action<EmulatedProcessor, MachineInstruction> Execute { get; }

	/// <param name="instruction">What the decoder says.</param>
	public MachineInstruction(in Instruction instruction)
	{
		Address = instruction.IP;
		Next = instruction.NextIP;
		Mnemonic = instruction.Mnemonic;
		Condition = instruction.ConditionCode;
		IsRepeated = instruction.HasRepPrefix || instruction.HasRepnePrefix;
		EndsBlock = instruction.FlowControl is not FlowControl.Next;
		First = Read(instruction, 0);
		Second = Read(instruction, 1);
		Third = Read(instruction, 2);
		Execute = Find(instruction);
	}

	private static Action<EmulatedProcessor, MachineInstruction> Find(in Instruction instruction)
	{
		// Instructions of newer processors have three operands and other rules about the upper half of the registers.
		Action<EmulatedProcessor, MachineInstruction>? result = instruction.Encoding is EncodingKind.Legacy
			? IntegerInstructions.Find(instruction.Mnemonic) ?? FlowInstructions.Find(instruction.Mnemonic) ?? VectorInstructions.Find(instruction.Mnemonic) ?? VectorIntegerInstructions.Find(instruction.Mnemonic)
			: null;
		if (result is not null)
		{
			return result;
		}
		string reason = $"instruction {instruction.Mnemonic}";
		return (_, i) => throw new NotPossibleException(reason, $"{i.Address:X}");
	}

	private static bool HasShortAddress(in Instruction instruction)
	{
		return instruction.MemoryBase.IsGPR32() || instruction.MemoryIndex.IsGPR32();
	}

	private static MachineOperand Read(in Instruction instruction, int index)
	{
		if (index >= instruction.OpCount)
		{
			return default;
		}
		switch (instruction.GetOpKind(index))
		{
			case OpKind.Register:
				Register register = instruction.GetOpRegister(index);
				OperandPlace place = register.IsVectorRegister() ? OperandPlace.Vector : OperandPlace.Register;
				bool isHigh = register is Register.AH or Register.BH or Register.CH or Register.DH;
				return new MachineOperand(place, register.GetFullRegister().GetNumber(), register.GetSize(), isHigh, -1, 0, 0, false);
			case OpKind.Memory:
				// The address behind the instruction is already in the constant part if it is relative to the instruction.
				Register first = instruction.IsIPRelativeMemoryOperand ? Register.None : instruction.MemoryBase;
				return new MachineOperand(OperandPlace.Memory, GetNumber(first), instruction.MemorySize.GetSize(), false, GetNumber(instruction.MemoryIndex), instruction.MemoryIndexScale, instruction.MemoryDisplacement64, instruction.MemorySegment is Register.GS, HasShortAddress(instruction));
			case OpKind.NearBranch64:
				return new MachineOperand(OperandPlace.Constant, -1, sizeof(ulong), false, -1, 0, instruction.NearBranch64, false);
			case OpKind.Immediate8 or OpKind.Immediate8_2nd or OpKind.Immediate16 or OpKind.Immediate32 or OpKind.Immediate64 or OpKind.Immediate8to16 or OpKind.Immediate8to32 or OpKind.Immediate8to64 or OpKind.Immediate32to64:
				return new MachineOperand(OperandPlace.Constant, -1, sizeof(ulong), false, -1, 0, instruction.GetImmediate(index), false);
			default:
				// Instructions that copy memory have fixed registers, and their code knows them.
				return default;
		}
	}

	private static int GetNumber(Register register)
	{
		return register is Register.None ? -1 : register.GetNumber();
	}
}
