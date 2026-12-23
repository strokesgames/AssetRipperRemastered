namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// The code between the comparison of a <c>switch</c> and its computed jump. It only computes the address.
/// </summary>
internal sealed class JumpTableCode : RuntimeRegion
{
	protected override string Name => "jump table";

	protected override bool IsComplete => false;

	/// <summary>
	/// The code ends with the jump. If anything else is found, the comparison is an ordinary branch.
	/// </summary>
	protected override bool CanLeave => true;

	public JumpTableCode(LiftingContext context, ManagedMemory memory)
		: base(context.Services, context.Terms, context.Graph, memory)
	{
	}
}
