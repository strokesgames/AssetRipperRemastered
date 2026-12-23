using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// Thrown when no statement of a block does a check that the machine code does there.
/// </summary>
internal sealed class UnusedCheckException : StubException
{
	/// <summary>
	/// The number of the block.
	/// </summary>
	public int Block { get; }

	/// <summary>
	/// The number of the check among the effects of the block.
	/// </summary>
	public int Effect { get; }

	public UnusedCheckException(int block, int effect, StubReason reason, string? detail)
		: base(reason, detail)
	{
		Block = block;
		Effect = effect;
	}
}
