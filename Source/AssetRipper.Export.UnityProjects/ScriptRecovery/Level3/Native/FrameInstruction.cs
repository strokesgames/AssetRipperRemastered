using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using Iced.Intel;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// What a call does to the stack before the called function starts, or what a return does to it. The jump comes behind it.
/// </summary>
/// <remarks>
/// It takes the place of a call or a return if the code of the called function is a part of the method, see
/// <see cref="InlinedCode"/>.
/// </remarks>
internal sealed class FrameInstruction : NativeInstruction
{
	private readonly bool isCall;
	private readonly ulong returnAddress;

	/// <summary>
	/// Whether the code of the function comes next. Otherwise it has come to its end.
	/// </summary>
	public bool IsCall => isCall;

	/// <inheritdoc/>
	public override ulong IP { get; }

	/// <inheritdoc/>
	public override ulong NextIP => IP + 1;

	/// <inheritdoc/>
	public override FlowControl FlowControl => FlowControl.Next;

	/// <inheritdoc/>
	public override bool HasTarget => false;

	/// <inheritdoc/>
	public override ulong NearBranchTarget => 0;

	/// <inheritdoc/>
	public override string Name => isCall ? "enter" : "leave";

	/// <inheritdoc/>
	public override bool IsPlainReturn => false;

	/// <inheritdoc/>
	public override bool IsDivision => false;

	/// <inheritdoc/>
	public override bool IsAtomic => false;

	/// <inheritdoc/>
	public override bool MayStore => isCall;

	/// <inheritdoc/>
	public override bool IsMove => false;

	/// <inheritdoc/>
	public override bool HasEffect => false;

	/// <inheritdoc/>
	public override bool CanBeInLeaf => false;

	/// <inheritdoc/>
	public override NativeRegister? ChosenRegister => null;

	private FrameInstruction(ulong address, bool isCall, ulong returnAddress)
	{
		IP = address;
		this.isCall = isCall;
		this.returnAddress = returnAddress;
	}

	/// <summary>
	/// Puts a return address on the stack.
	/// </summary>
	/// <param name="address">The address of the instruction.</param>
	/// <param name="returnAddress">The address to which the called function returns.</param>
	public static FrameInstruction Enter(ulong address, ulong returnAddress)
	{
		return new FrameInstruction(address, true, returnAddress);
	}

	/// <summary>
	/// Removes the same return address from the stack.
	/// </summary>
	public static FrameInstruction Leave(ulong address, ulong returnAddress)
	{
		return new FrameInstruction(address, false, returnAddress);
	}

	/// <inheritdoc/>
	/// <exception cref="StubException">The function does not return to its caller with the stack that it got.</exception>
	public override void Execute(TermFactory terms, NativeState state, INativeMemory memory)
	{
		NativeRegister register = state.Registers.StackPointer;
		int size = state.Registers.ReturnAddressSize;
		Term step = terms.Constant((UInt128)size, 64);
		Term expected = terms.Runtime(new RuntimeValue(RuntimeValueKind.ReturnAddress, null, returnAddress), 64);
		if (isCall)
		{
			state.Write(register, terms.Subtract(state.Read(register), step));
			state.Frame.Store(state.GetStackPointer(), expected);
			return;
		}
		if (state.Frame.Load(terms, state.GetStackPointer(), size) != expected)
		{
			throw new StubException(StubReason.UnknownNativeFunction, "function that does not restore the stack");
		}
		state.Write(register, terms.Add(state.Read(register), step));
	}

	/// <inheritdoc/>
	public override bool IsMemoryBarrier(NativeState state)
	{
		return false;
	}

	/// <inheritdoc/>
	public override Term? GetCondition(TermFactory terms, NativeState state)
	{
		return null;
	}

	/// <inheritdoc/>
	public override Term ReadTarget(TermFactory terms, NativeState state, INativeMemory memory)
	{
		throw new InvalidOperationException("The instruction has no target.");
	}

	/// <inheritdoc/>
	public override NativeDivision Divide(TermFactory terms, NativeState state, INativeMemory memory)
	{
		throw new InvalidOperationException("The instruction divides nothing.");
	}

	/// <inheritdoc/>
	public override bool TryGetCopy(out NativeRegister target, out NativeRegister source)
	{
		(target, source) = default((NativeRegister, NativeRegister));
		return false;
	}

	/// <inheritdoc/>
	public override bool Writes(NativeRegister register)
	{
		return register == (NativeRegister)Register.RSP;
	}

	/// <inheritdoc/>
	public override ResultUse? GetResultUse()
	{
		return null;
	}
}
