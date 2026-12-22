using Iced.Intel;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// Recognizes the instructions that compilers use as a memory barrier.
/// </summary>
internal static class MemoryBarriers
{
	/// <summary>
	/// Whether an instruction orders memory accesses and does nothing else: <c>mfence</c>, or the faster <c>lock or [rsp], 0</c>,
	/// which writes back what was on the stack. The zero can be in a register.
	/// </summary>
	public static bool Contains(NativeState state, in Instruction instruction)
	{
		if (instruction.Mnemonic is Mnemonic.Mfence)
		{
			return true;
		}
		if (instruction is not { Mnemonic: Mnemonic.Or, HasLockPrefix: true, Op0Kind: OpKind.Memory, MemoryBase: Register.RSP, MemoryIndex: Register.None })
		{
			return false;
		}
		return instruction.Op1Kind is OpKind.Register ? state.Read(instruction.Op1Register).IsZero : instruction.GetImmediate(1) == 0;
	}
}
