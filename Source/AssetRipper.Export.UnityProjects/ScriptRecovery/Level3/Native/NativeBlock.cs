using Iced.Intel;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// Instructions that are always executed one after the other.
/// </summary>
/// <param name="Instructions">
/// The instructions, at least one. Only the last one can jump, return or stop, and a jump can only lead to the first one.
/// </param>
internal sealed record NativeBlock(ImmutableArray<Instruction> Instructions)
{
	/// <summary>
	/// The address of the first instruction.
	/// </summary>
	public ulong Address => Instructions[0].IP;

	/// <summary>
	/// The last instruction.
	/// </summary>
	public Instruction Last => Instructions[^1];

	/// <summary>
	/// The address after the last instruction.
	/// </summary>
	public ulong End => Instructions[^1].NextIP;
}
