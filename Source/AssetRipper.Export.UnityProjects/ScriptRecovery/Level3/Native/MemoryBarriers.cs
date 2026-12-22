using Iced.Intel;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// Recognizes the instructions that compilers use as a memory barrier.
/// </summary>
internal static class MemoryBarriers
{
	/// <summary>
	/// Whether an instruction orders memory accesses and does nothing else: <c>mfence</c>, or the faster <c>lock or [rsp], 0</c>,
	/// which writes back what was on the stack.
	/// </summary>
	public static bool Contains(in Instruction instruction)
	{
		return instruction.Mnemonic is Mnemonic.Mfence
			|| (instruction is { Mnemonic: Mnemonic.Or, HasLockPrefix: true, Op0Kind: OpKind.Memory, MemoryBase: Register.RSP, MemoryIndex: Register.None }
				&& instruction.Op1Kind is not OpKind.Register && instruction.GetImmediate(1) == 0);
	}
}
