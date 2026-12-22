using Iced.Intel;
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
internal sealed record CodeRun(ImmutableArray<Instruction> Instructions, CodeRunEnd End, ulong Next)
{
	/// <summary>
	/// The last instruction. Only a run that <see cref="CodeRunEnd.Unreadable"/> ends can have none.
	/// </summary>
	public Instruction Last => Instructions[^1];
}
