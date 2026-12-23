using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Handlers;

/// <summary>
/// Says that the blocks of a <c>try</c> block have no common start.
/// </summary>
/// <remarks>
/// If the block starts with a test, the test can be in the same block of the machine code as the last call before it. Then the block has
/// to be divided behind the call.
/// </remarks>
internal sealed class SeveralEntriesException : StubException
{
	/// <summary>
	/// The address of the instruction behind which a new block can help, or null if nothing does.
	/// </summary>
	public ulong? Cut { get; }

	public SeveralEntriesException(ulong? cut)
		: base(StubReason.ExceptionHandler, "try block with several entries")
	{
		Cut = cut;
	}
}
