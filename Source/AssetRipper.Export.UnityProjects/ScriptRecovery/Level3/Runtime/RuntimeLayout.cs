using System.Collections.Frozen;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

/// <summary>
/// The offsets that are known for a binary.
/// </summary>
/// <remarks>
/// An offset is proven if at least one piece of code shows it and every piece of code shows the expected one. Immutable.
/// </remarks>
internal sealed class RuntimeLayout : IRuntimeLayout
{
	private readonly FrozenDictionary<RuntimeOffset, int> proven;
	private readonly FrozenSet<RuntimeOffset> contradicted;

	/// <param name="expected">The offsets that the version of Unity should have.</param>
	/// <param name="found">The offsets that code in the binary shows. One offset can occur several times.</param>
	public RuntimeLayout(IReadOnlyDictionary<RuntimeOffset, int> expected, ImmutableArray<(RuntimeOffset Offset, int Value)> found)
	{
		Dictionary<RuntimeOffset, int> agreed = [];
		HashSet<RuntimeOffset> disputed = [];
		foreach ((RuntimeOffset offset, int value) in found)
		{
			if (expected.TryGetValue(offset, out int expectedValue) && value == expectedValue)
			{
				agreed[offset] = value;
			}
			else
			{
				disputed.Add(offset);
			}
		}
		proven = agreed.Where(p => !disputed.Contains(p.Key)).ToFrozenDictionary();
		contradicted = disputed.ToFrozenSet();
	}

	/// <inheritdoc/>
	public RuntimeOffsetStatus GetStatus(RuntimeOffset offset)
	{
		return proven.ContainsKey(offset) ? RuntimeOffsetStatus.Proven
			: contradicted.Contains(offset) ? RuntimeOffsetStatus.Contradicted
			: RuntimeOffsetStatus.Unproven;
	}

	/// <inheritdoc/>
	public bool TryGet(RuntimeOffset offset, out int value)
	{
		return proven.TryGetValue(offset, out value);
	}
}
