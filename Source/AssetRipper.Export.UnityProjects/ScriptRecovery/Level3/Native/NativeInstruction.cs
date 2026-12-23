using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using Iced.Intel;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// An instruction of any processor, with everything that whoever follows code has to know about it.
/// </summary>
/// <remarks>
/// The names are those of the x86 decoder, whose way to divide instructions by what happens after them fits other processors too.
/// Instructions never change and can be shared between threads.
/// </remarks>
internal abstract class NativeInstruction
{
	/// <summary>
	/// The address.
	/// </summary>
	public abstract ulong IP { get; }

	/// <summary>
	/// The address behind it.
	/// </summary>
	public abstract ulong NextIP { get; }

	/// <summary>
	/// What happens after it.
	/// </summary>
	public abstract FlowControl FlowControl { get; }

	/// <summary>
	/// Whether it is a jump or a call to <see cref="NearBranchTarget"/>.
	/// </summary>
	public abstract bool HasTarget { get; }

	/// <summary>
	/// The address that a jump or a call leads to if it is a part of the instruction.
	/// </summary>
	public abstract ulong NearBranchTarget { get; }

	/// <summary>
	/// The name of the instruction, for messages.
	/// </summary>
	public abstract string Name { get; }

	/// <summary>
	/// Whether it returns to the caller and does nothing else.
	/// </summary>
	public abstract bool IsPlainReturn { get; }

	/// <summary>
	/// Whether it uses the zero flag that an instruction before it has left.
	/// </summary>
	public virtual bool ReadsZeroFlag => false;

	/// <summary>
	/// Whether the zero flag can be another one after it.
	/// </summary>
	public virtual bool ChangesZeroFlag => true;

	/// <summary>
	/// Whether it stops the program. Compilers write it where control never comes.
	/// </summary>
	public virtual bool IsTrap => false;

	/// <summary>
	/// Whether it divides integers, which only <see cref="Divide"/> can do.
	/// </summary>
	public abstract bool IsDivision { get; }

	/// <summary>
	/// Whether it changes memory in a way that no other processor can see half done.
	/// </summary>
	public abstract bool IsAtomic { get; }

	/// <summary>
	/// Whether it can write memory.
	/// </summary>
	public abstract bool MayStore { get; }

	/// <summary>
	/// Whether it only computes with registers and constants, so that executing it never fails, or jumps.
	/// </summary>
	public abstract bool IsMove { get; }

	/// <summary>
	/// Whether it can change memory outside the stack or fail by itself.
	/// </summary>
	public abstract bool HasEffect { get; }

	/// <summary>
	/// Whether it can be in a function that has no unwind information although its platform requires some for all others.
	/// </summary>
	public abstract bool CanBeInLeaf { get; }

	/// <summary>
	/// The whole register that gets one of two values depending on a condition, or null if the instruction does something else.
	/// </summary>
	public abstract NativeRegister? ChosenRegister { get; }

	/// <summary>
	/// Whether it orders memory accesses and does nothing else.
	/// </summary>
	public abstract bool IsMemoryBarrier(NativeState state);

	/// <summary>
	/// Does what the instruction does, unless it is a jump, a call, a return, a barrier or a division.
	/// </summary>
	/// <exception cref="StubException">The instruction is not implemented, or one of its addresses is not understood.</exception>
	public abstract void Execute(TermFactory terms, NativeState state, INativeMemory memory);

	/// <summary>
	/// The condition under which a conditional jump is taken, or null if it depends on something that is not implemented.
	/// </summary>
	public abstract Term? GetCondition(TermFactory terms, NativeState state);

	/// <summary>
	/// The address that an indirect jump or call leads to.
	/// </summary>
	public abstract Term ReadTarget(TermFactory terms, NativeState state, INativeMemory memory);

	/// <summary>
	/// Divides two integers.
	/// </summary>
	/// <returns>What the caller needs to decide whether the division can fail.</returns>
	/// <exception cref="StubException">The operands are not understood.</exception>
	public abstract NativeDivision Divide(TermFactory terms, NativeState state, INativeMemory memory);

	/// <summary>
	/// Whether it copies one whole register to another and does nothing else.
	/// </summary>
	public abstract bool TryGetCopy(out NativeRegister target, out NativeRegister source);

	/// <summary>
	/// Whether it changes a register or a part of it.
	/// </summary>
	public abstract bool Writes(NativeRegister register);

	/// <summary>
	/// How it uses the register in which a function returns something, or null if it does not read it or only copies it.
	/// </summary>
	public abstract ResultUse? GetResultUse();

	public override string ToString()
	{
		return $"{IP:x} {Name}";
	}
}
