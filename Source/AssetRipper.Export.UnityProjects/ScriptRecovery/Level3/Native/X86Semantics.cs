using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using Iced.Intel;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// What each x86-64 instruction does to registers, flags and memory.
/// </summary>
/// <remarks>
/// <para>
/// The meaning is exact. Where the processor manuals leave a flag or a register undefined, it becomes undefined here too, even if all
/// known processors agree on a value. An instruction or a form of one that is not implemented is refused.
/// </para>
/// <para>
/// Jumps, calls, returns, barriers and divisions are not here: they need to know more than the state.
/// </para>
/// </remarks>
internal static class X86Semantics
{
	/// <summary>
	/// Executes an instruction.
	/// </summary>
	/// <exception cref="StubException">The instruction is not implemented, or one of its addresses is not understood.</exception>
	public static void Execute(TermFactory terms, NativeState state, INativeMemory memory, in Instruction instruction)
	{
		InstructionContext context = new(terms, state, memory, instruction);
		bool hasExchangedMemory = instruction.Mnemonic is Mnemonic.Xchg && (instruction.Op0Kind is OpKind.Memory || instruction.Op1Kind is OpKind.Memory);
		if (instruction.HasLockPrefix || hasExchangedMemory)
		{
			throw new StubException(StubReason.UnsupportedInstruction, $"atomic {instruction.Mnemonic}");
		}
		if (!X86IntegerSemantics.TryExecute(context) && !X86VectorSemantics.TryExecute(context))
		{
			throw context.Unsupported();
		}
	}
}
