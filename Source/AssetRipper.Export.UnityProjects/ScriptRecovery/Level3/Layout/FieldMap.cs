using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;

/// <summary>
/// The leaves in an object, a structure or the static storage of a class, by offset.
/// </summary>
internal sealed class FieldMap
{
	private readonly bool isComplete;

	/// <summary>
	/// The leaves, sorted by offset. No two of them share a byte.
	/// </summary>
	public ImmutableArray<LayoutLeaf> Leaves { get; }

	private FieldMap(ImmutableArray<LayoutLeaf> leaves, bool isComplete)
	{
		Leaves = leaves;
		this.isComplete = isComplete;
	}

	/// <summary>
	/// Creates a map, or returns null if two leaves overlap or one is not where a value of its size can be.
	/// </summary>
	/// <param name="leaves">The leaves in any order.</param>
	/// <param name="isComplete">Whether every field is among them, so that a gap between two leaves is certainly padding.</param>
	public static FieldMap? Create(IEnumerable<LayoutLeaf> leaves, bool isComplete)
	{
		ImmutableArray<LayoutLeaf> sorted = [.. leaves.OrderBy(l => l.Offset)];
		for (int i = 0; i < sorted.Length; i++)
		{
			LayoutLeaf leaf = sorted[i];
			if (leaf.Offset < 0 || leaf.Size <= 0 || leaf.Offset % leaf.Size != 0 || (i > 0 && sorted[i - 1].Offset + sorted[i - 1].Size > leaf.Offset))
			{
				return null;
			}
		}
		return new FieldMap(sorted, isComplete);
	}

	/// <summary>
	/// The leaves that a range of bytes touches, or null if part of the range is not known to be a leaf or padding.
	/// </summary>
	/// <remarks>
	/// What comes after the last leaf is never known: a derived class can have fields there.
	/// </remarks>
	public ImmutableArray<LayoutLeaf>? Find(int offset, int size)
	{
		if (size <= 0 || offset < 0 || Leaves.IsEmpty)
		{
			return null;
		}
		long end = (long)offset + size;
		ImmutableArray<LayoutLeaf>.Builder result = ImmutableArray.CreateBuilder<LayoutLeaf>();
		int covered = 0;
		foreach (LayoutLeaf leaf in Leaves)
		{
			if (leaf.Offset < end && offset < leaf.Offset + leaf.Size)
			{
				result.Add(leaf);
				covered += (int)(long.Min(end, leaf.Offset + leaf.Size) - int.Max(offset, leaf.Offset));
			}
		}
		bool hasGap = covered < size;
		bool isInside = offset >= Leaves[0].Offset && end <= Leaves[^1].Offset + Leaves[^1].Size;
		return result.Count == 0 || (hasGap && !(isComplete && isInside)) ? null : result.ToImmutable();
	}
}
