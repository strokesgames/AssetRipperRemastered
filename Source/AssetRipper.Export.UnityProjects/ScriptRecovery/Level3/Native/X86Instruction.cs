using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using Iced.Intel;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// An instruction of an x86-64 processor.
/// </summary>
internal sealed class X86Instruction : NativeInstruction
{
	/// <summary>
	/// It keeps some memory between its uses and must not be shared.
	/// </summary>
	[ThreadStatic]
	private static InstructionInfoFactory? informationFactory;

	private readonly Instruction instruction;

	/// <summary>
	/// The decoded instruction.
	/// </summary>
	public ref readonly Instruction Value => ref instruction;

	/// <inheritdoc/>
	public override ulong IP => instruction.IP;

	/// <inheritdoc/>
	public override ulong NextIP => instruction.NextIP;

	/// <inheritdoc/>
	public override FlowControl FlowControl => instruction.FlowControl;

	/// <inheritdoc/>
	public override bool HasTarget => instruction.Op0Kind is OpKind.NearBranch64;

	/// <inheritdoc/>
	public override ulong NearBranchTarget => instruction.NearBranchTarget;

	/// <inheritdoc/>
	public override string Name => instruction.Mnemonic.ToString();

	/// <inheritdoc/>
	public override bool ReadsZeroFlag => (instruction.RflagsRead & RflagsBits.ZF) != 0;

	/// <inheritdoc/>
	public override bool ChangesZeroFlag => (instruction.RflagsModified & RflagsBits.ZF) != 0 || instruction.FlowControl is FlowControl.Call or FlowControl.IndirectCall;

	/// <inheritdoc/>
	public override bool IsTrap => instruction.Code is Code.Int3 or Code.Ud2;

	/// <summary>
	/// Whether it returns without removing arguments, which none of the calling conventions asks for. Some returns say so with a zero.
	/// </summary>
	public override bool IsPlainReturn => instruction.FlowControl is FlowControl.Return && (instruction.OpCount == 0 || instruction.GetImmediate(0) == 0);

	/// <inheritdoc/>
	public override bool IsDivision => instruction.Mnemonic is Mnemonic.Div or Mnemonic.Idiv;

	/// <inheritdoc/>
	public override bool IsAtomic => instruction.HasLockPrefix;

	/// <summary>
	/// Whether it can write memory. Reading a stack slot back is allowed, pushing is not.
	/// </summary>
	public override bool MayStore => instruction.Mnemonic is Mnemonic.Push
		|| (instruction.OpCount > 0 && instruction.Op0Kind is OpKind.Memory && instruction.Mnemonic is not (Mnemonic.Cmp or Mnemonic.Test));

	/// <inheritdoc/>
	public override bool IsMove
	{
		get
		{
			bool usesMemory = instruction.Mnemonic is not (Mnemonic.Lea or Mnemonic.Nop) && HasMemoryOperand();
			return instruction.FlowControl is FlowControl.ConditionalBranch or FlowControl.UnconditionalBranch
				|| (!usesMemory && instruction.Mnemonic is Mnemonic.Mov or Mnemonic.Movzx or Mnemonic.Movsx or Mnemonic.Movsxd or Mnemonic.Xor or Mnemonic.Test or Mnemonic.Cmp or Mnemonic.Lea or Mnemonic.Nop
					or (>= Mnemonic.Cmova and <= Mnemonic.Cmovs) or (>= Mnemonic.Seta and <= Mnemonic.Sets));
		}
	}

	/// <inheritdoc/>
	public override bool HasEffect
	{
		get
		{
			if (instruction.HasLockPrefix || IsDivision)
			{
				return true;
			}
			foreach (UsedMemory memory in GetInformation().GetUsedMemory())
			{
				bool isRead = memory.Access is OpAccess.Read or OpAccess.CondRead or OpAccess.NoMemAccess;
				if (!isRead && memory.Base is not Register.RSP)
				{
					return true;
				}
			}
			return false;
		}
	}

	/// <inheritdoc/>
	public override bool CanBeInLeaf => LeafFunctions.CanContain(instruction);

	/// <inheritdoc/>
	public override NativeRegister? ChosenRegister => instruction.Mnemonic is >= Mnemonic.Cmova and <= Mnemonic.Cmovs && instruction.Op0Register.IsGPR64() ? instruction.Op0Register : null;

	public X86Instruction(in Instruction instruction)
	{
		this.instruction = instruction;
	}

	/// <inheritdoc/>
	public override bool IsMemoryBarrier(NativeState state)
	{
		return MemoryBarriers.Contains(state, instruction);
	}

	/// <inheritdoc/>
	public override void Execute(TermFactory terms, NativeState state, INativeMemory memory)
	{
		X86Semantics.Execute(terms, state, memory, instruction);
	}

	/// <inheritdoc/>
	public override Term? GetCondition(TermFactory terms, NativeState state)
	{
		return instruction.ConditionCode is ConditionCode.None || !HasTarget ? null : X86Conditions.Get(terms, state.Flags, instruction.ConditionCode);
	}

	/// <inheritdoc/>
	public override Term ReadTarget(TermFactory terms, NativeState state, INativeMemory memory)
	{
		return new InstructionContext(terms, state, memory, instruction).Read(0);
	}

	/// <inheritdoc/>
	public override NativeDivision Divide(TermFactory terms, NativeState state, INativeMemory memory)
	{
		return X86DivisionSemantics.Execute(new InstructionContext(terms, state, memory, instruction));
	}

	/// <inheritdoc/>
	public override bool TryGetCopy(out NativeRegister target, out NativeRegister source)
	{
		bool isCopy = instruction.Mnemonic is Mnemonic.Mov && instruction.Op0Kind is OpKind.Register && instruction.Op1Kind is OpKind.Register
			&& instruction.Op0Register.IsGPR64() && instruction.Op1Register.IsGPR64();
		(target, source) = isCopy ? (instruction.Op0Register, instruction.Op1Register) : default((NativeRegister, NativeRegister));
		return isCopy;
	}

	/// <inheritdoc/>
	public override bool Writes(NativeRegister register)
	{
		foreach (UsedRegister used in GetInformation().GetUsedRegisters())
		{
			if (used.Access is not (OpAccess.Read or OpAccess.CondRead or OpAccess.NoMemAccess) && IsPartOf(used.Register, register))
			{
				return true;
			}
		}
		return false;
	}

	/// <inheritdoc/>
	public override ResultUse? GetResultUse()
	{
		informationFactory ??= new InstructionInfoFactory();
		return X86ResultUses.Find(informationFactory, instruction);
	}

	private static bool IsPartOf(Register part, NativeRegister register)
	{
		return register.IsVector
			? part.IsVectorRegister() && part.GetNumber() == register.Index
			: part.IsGPR() && part.GetFullRegister() - Register.RAX == register.Index;
	}

	private InstructionInfo GetInformation()
	{
		informationFactory ??= new InstructionInfoFactory();
		return informationFactory.GetInfo(instruction);
	}

	private bool HasMemoryOperand()
	{
		for (int i = 0; i < instruction.OpCount; i++)
		{
			if (instruction.GetOpKind(i) is OpKind.Memory)
			{
				return true;
			}
		}
		return false;
	}
}
