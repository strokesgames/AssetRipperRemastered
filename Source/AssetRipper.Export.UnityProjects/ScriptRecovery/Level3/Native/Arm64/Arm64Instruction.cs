using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using Iced.Intel;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native.Arm64;

/// <summary>
/// An instruction of an ARM64 processor.
/// </summary>
internal sealed class Arm64Instruction : NativeInstruction
{
	private readonly Arm64Code code;

	/// <summary>
	/// The word and what it means.
	/// </summary>
	public ref readonly Arm64Code Value => ref code;

	/// <inheritdoc/>
	public override ulong IP => code.Address;

	/// <inheritdoc/>
	public override ulong NextIP => code.Address + Arm64Code.Size;

	/// <inheritdoc/>
	public override FlowControl FlowControl => code.FlowControl;

	/// <inheritdoc/>
	public override bool HasTarget => code.HasTarget;

	/// <inheritdoc/>
	public override ulong NearBranchTarget => code.HasTarget ? code.Target : 0;

	/// <inheritdoc/>
	public override string Name => code.Name;

	/// <summary>
	/// Whether it returns to the address in <c>x30</c>, where a call leaves it.
	/// </summary>
	public override bool IsPlainReturn => code.Operation is Arm64Operation.Return && NativeRegister.General(code.Rn) == RegisterFile.Arm64.ReturnAddress;

	/// <inheritdoc/>
	public override bool IsDivision => code.Operation is Arm64Operation.DivideSigned or Arm64Operation.DivideUnsigned;

	/// <inheritdoc/>
	public override bool IsAtomic => code.Operation is Arm64Operation.Atomic or Arm64Operation.LoadExclusive or Arm64Operation.StoreExclusive or Arm64Operation.LoadAcquire or Arm64Operation.StoreRelease;

	/// <inheritdoc/>
	public override bool MayStore => code.Operation is Arm64Operation.Store or Arm64Operation.StorePair or Arm64Operation.Atomic or Arm64Operation.StoreExclusive or Arm64Operation.StoreRelease or Arm64Operation.Unknown;

	/// <inheritdoc/>
	public override bool IsMove => code.Operation switch
	{
		Arm64Operation.Jump or Arm64Operation.JumpIf or Arm64Operation.JumpIfZero or Arm64Operation.JumpIfBit or Arm64Operation.Hint => true,
		Arm64Operation.DivideSigned or Arm64Operation.DivideUnsigned => false,
		>= Arm64Operation.Address and <= Arm64Operation.Extract or >= Arm64Operation.And and <= Arm64Operation.CountLeadingSigns => true,
		_ => false,
	};

	/// <summary>
	/// Whether it can change memory outside the stack. No instruction of ARM64 fails by itself, but a division may stand for one that does.
	/// </summary>
	public override bool HasEffect => IsDivision || IsAtomic || code.Operation is Arm64Operation.Unknown or Arm64Operation.Barrier
		|| (code.Operation is Arm64Operation.Store or Arm64Operation.StorePair && code.Rn != Arm64Code.StackPointerOrZero);

	/// <summary>
	/// ELF files describe all functions.
	/// </summary>
	public override bool CanBeInLeaf => false;

	/// <inheritdoc/>
	public override NativeRegister? ChosenRegister => code.Operation is Arm64Operation.Select && code.Is64Bit && code.Rd != Arm64Code.StackPointerOrZero ? NativeRegister.General(code.Rd) : null;

	public Arm64Instruction(in Arm64Code code)
	{
		this.code = code;
	}

	/// <inheritdoc/>
	public override bool IsMemoryBarrier(NativeState state)
	{
		return code.Operation is Arm64Operation.Barrier;
	}

	/// <inheritdoc/>
	public override void Execute(TermFactory terms, NativeState state, INativeMemory memory)
	{
		Arm64Semantics.Execute(new Arm64State(terms, state, memory, code.Address), code);
	}

	/// <inheritdoc/>
	public override Term? GetCondition(TermFactory terms, NativeState state)
	{
		Term? condition = Arm64Semantics.GetCondition(new Arm64State(terms, state, null, code.Address), code);
		return condition is null ? null : ClassStructures.Interpret(terms, condition);
	}

	/// <inheritdoc/>
	public override Term ReadTarget(TermFactory terms, NativeState state, INativeMemory memory)
	{
		return state.Read(NativeRegister.General(code.Rn));
	}

	/// <inheritdoc/>
	public override NativeDivision Divide(TermFactory terms, NativeState state, INativeMemory memory)
	{
		return Arm64IntegerSemantics.Divide(new Arm64State(terms, state, memory, code.Address), code);
	}

	/// <inheritdoc/>
	public override bool TryGetCopy(out NativeRegister target, out NativeRegister source)
	{
		bool isCopy = code.Operation is Arm64Operation.Or && code.Is64Bit && code.Rn == Arm64Code.StackPointerOrZero && !code.Has(21) && code.Get(10, 6) == 0
			&& code.Rd != Arm64Code.StackPointerOrZero && code.Rm != Arm64Code.StackPointerOrZero;
		(target, source) = isCopy ? (NativeRegister.General(code.Rd), NativeRegister.General(code.Rm)) : default((NativeRegister, NativeRegister));
		return isCopy;
	}

	/// <inheritdoc/>
	public override bool Writes(NativeRegister register)
	{
		return code.Operation is Arm64Operation.Unknown || Arm64Registers.GetWritten(code).Contains(register);
	}

	/// <inheritdoc/>
	public override ResultUse? GetResultUse()
	{
		return Arm64ResultUses.Find(code);
	}
}
