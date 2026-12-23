using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// The blocks of a method that a search has looked at, to know whether it would find the same in a changed method.
/// </summary>
internal sealed class BlockReads
{
	private readonly LiftedMethod method;
	private readonly HashSet<int> indices = [];

	public BlockReads(LiftedMethod method)
	{
		this.method = method;
	}

	/// <summary>
	/// A block that the search needs. It may use the number of a block and the targets of its edges without asking.
	/// </summary>
	public LiftedBlock Get(int index)
	{
		indices.Add(index);
		return method.Blocks[index];
	}

	/// <summary>
	/// Adds the blocks of another search in the same method, whose result was used.
	/// </summary>
	public void Add(BlockReads other)
	{
		indices.UnionWith(other.indices);
	}

	/// <summary>
	/// Whether nothing is different in another version of the method that the search has used.
	/// </summary>
	public bool AreSame(LiftedMethod other)
	{
		if (other == method)
		{
			return true;
		}
		if (other.Blocks.Length != method.Blocks.Length || !other.Variables.SequenceEqual(method.Variables))
		{
			return false;
		}
		for (int i = 0; i < method.Blocks.Length; i++)
		{
			if (other.Blocks[i] != method.Blocks[i] && (indices.Contains(i) || !HaveSameTargets(other.Blocks[i], method.Blocks[i])))
			{
				return false;
			}
		}
		return true;
	}

	private static bool HaveSameTargets(LiftedBlock a, LiftedBlock b)
	{
		return a.Exit.Edges.Select(e => e.Target).SequenceEqual(b.Exit.Edges.Select(e => e.Target));
	}
}
