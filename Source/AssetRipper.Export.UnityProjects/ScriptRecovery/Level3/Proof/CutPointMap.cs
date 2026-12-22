using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;

/// <summary>
/// Finds the cut points of a witness that fits its body.
/// </summary>
internal sealed class CutPointMap
{
	private readonly Dictionary<(int Block, int Instruction), CutPoint> cutPoints = [];

	/// <summary>
	/// The indices of the instructions at which the evaluation of the IL stops.
	/// </summary>
	public IReadOnlySet<int> Instructions { get; }

	public CutPointMap(ImmutableArray<CutPoint> cutPoints)
	{
		foreach (CutPoint cutPoint in cutPoints)
		{
			this.cutPoints.Add((cutPoint.Block, cutPoint.Instruction), cutPoint);
		}
		Instructions = cutPoints.Select(c => c.Instruction).ToHashSet();
	}

	/// <summary>
	/// What the witness claims if the machine code is at the start of a block and the IL at an instruction, or null if it does not say
	/// that both can be there at the same time.
	/// </summary>
	public CutPoint? Find(int block, int instruction)
	{
		return cutPoints.GetValueOrDefault((block, instruction));
	}
}
