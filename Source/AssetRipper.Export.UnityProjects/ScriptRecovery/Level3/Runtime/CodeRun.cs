using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

/// <summary>
/// Instructions that are executed one after the other.
/// </summary>
/// <param name="Instructions">
/// The instructions. Only the last one can be a jump, a call, a return or a trap. It is an ordinary instruction if the run was cut
/// off because it is too long.
/// </param>
/// <param name="End">What happens at the end.</param>
/// <param name="Next">The address after the last instruction.</param>
/// <param name="Pointer">
/// The address of the pointer through which the run ends with a jump or a call, for <see cref="CodeRunEnd.JumpThroughPointer"/> and
/// <see cref="CodeRunEnd.CallThroughPointer"/>.
/// </param>
internal sealed record CodeRun(ImmutableArray<NativeInstruction> Instructions, CodeRunEnd End, ulong Next, ulong Pointer = 0)
{
	/// <summary>
	/// Whether the run is nothing but a jump to a function of another library. That takes one instruction on x86-64, and all others only
	/// end with <see cref="CodeRunEnd.JumpThroughPointer"/> if the whole run is such a jump.
	/// </summary>
	public bool IsImportStub => End is CodeRunEnd.JumpThroughPointer && (Instructions.Length == 1 || Last is not X86Instruction);

	/// <summary>
	/// The last instruction. Only a run that <see cref="CodeRunEnd.Unreadable"/> ends can have none.
	/// </summary>
	public NativeInstruction Last => Instructions[^1];
}
