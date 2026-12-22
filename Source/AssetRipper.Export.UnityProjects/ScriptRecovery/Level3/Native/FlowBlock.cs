using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// A block while <see cref="BlockDiscovery"/> finds out what holds at its start.
/// </summary>
internal sealed class FlowBlock
{
	/// <summary>
	/// The number that the terms of the block have for the time being.
	/// </summary>
	public int Number { get; }

	/// <summary>
	/// The address of the first instruction.
	/// </summary>
	public ulong Address { get; }

	/// <summary>
	/// What is known at the start, or null for the start of the method.
	/// </summary>
	public BlockEntry? Entry { get; set; }

	/// <summary>
	/// The evaluator that has followed the block with the current <see cref="Entry"/>.
	/// </summary>
	public NativeEvaluator Evaluator { get; set; }

	/// <summary>
	/// How the block ends as far as it is known.
	/// </summary>
	public BlockFlow Flow { get; set; } = new(BlockExitKind.Jump, null, []);

	/// <summary>
	/// How often the block has been followed.
	/// </summary>
	public int Passes { get; set; }

	public FlowBlock(int number, ulong address, NativeEvaluator evaluator)
	{
		Number = number;
		Address = address;
		Evaluator = evaluator;
	}
}
