using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using Iced.Intel;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// An instruction in a copy of some code at other addresses, see <see cref="HandlerPart"/>.
/// </summary>
/// <remarks>
/// Only the instruction itself and jumps inside the code are at the new addresses. It still finds data and other functions where they are.
/// </remarks>
internal sealed class MovedInstruction : NativeInstruction
{
	private readonly NativeInstruction original;
	private readonly HandlerPart part;

	/// <inheritdoc/>
	public override ulong IP => original.IP + part.Distance;

	/// <inheritdoc/>
	public override ulong NextIP => original.NextIP + part.Distance;

	/// <inheritdoc/>
	public override FlowControl FlowControl => original.FlowControl;

	/// <inheritdoc/>
	public override bool HasTarget => original.HasTarget;

	/// <inheritdoc/>
	public override ulong NearBranchTarget => part.Range.Contains(original.NearBranchTarget) ? original.NearBranchTarget + part.Distance : original.NearBranchTarget;

	/// <inheritdoc/>
	public override string Name => original.Name;

	/// <inheritdoc/>
	public override bool IsPlainReturn => original.IsPlainReturn;

	/// <inheritdoc/>
	public override bool IsDivision => original.IsDivision;

	/// <inheritdoc/>
	public override bool IsAtomic => original.IsAtomic;

	/// <inheritdoc/>
	public override bool MayStore => original.MayStore;

	/// <inheritdoc/>
	public override bool IsMove => original.IsMove;

	/// <inheritdoc/>
	public override bool HasEffect => original.HasEffect;

	/// <inheritdoc/>
	public override bool CanBeInLeaf => original.CanBeInLeaf;

	/// <inheritdoc/>
	public override NativeRegister? ChosenRegister => original.ChosenRegister;

	/// <param name="original">The instruction at its place in the image.</param>
	/// <param name="part">The code to which it belongs.</param>
	public MovedInstruction(NativeInstruction original, HandlerPart part)
	{
		this.original = original;
		this.part = part;
	}

	/// <inheritdoc/>
	public override bool IsMemoryBarrier(NativeState state)
	{
		return original.IsMemoryBarrier(state);
	}

	/// <inheritdoc/>
	public override void Execute(TermFactory terms, NativeState state, INativeMemory memory)
	{
		original.Execute(terms, state, memory);
	}

	/// <inheritdoc/>
	public override Term? GetCondition(TermFactory terms, NativeState state)
	{
		return original.GetCondition(terms, state);
	}

	/// <inheritdoc/>
	public override Term ReadTarget(TermFactory terms, NativeState state, INativeMemory memory)
	{
		return original.ReadTarget(terms, state, memory);
	}

	/// <inheritdoc/>
	public override NativeDivision Divide(TermFactory terms, NativeState state, INativeMemory memory)
	{
		return original.Divide(terms, state, memory);
	}

	/// <inheritdoc/>
	public override bool TryGetCopy(out NativeRegister target, out NativeRegister source)
	{
		return original.TryGetCopy(out target, out source);
	}

	/// <inheritdoc/>
	public override bool Writes(NativeRegister register)
	{
		return original.Writes(register);
	}

	/// <inheritdoc/>
	public override ResultUse? GetResultUse()
	{
		return original.GetResultUse();
	}
}
