using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

/// <summary>
/// Describes for the export report what was found out about the runtime of a game.
/// </summary>
internal static class RuntimeSummary
{
	/// <summary>
	/// One line for each offset of the runtime's structures: the place in the structure and how certain it is.
	/// </summary>
	/// <param name="layout">What is known about the offsets.</param>
	/// <param name="found">The offsets that the code of the game shows.</param>
	public static IEnumerable<(string Offset, string Status)> GetOffsets(IRuntimeLayout layout, ImmutableArray<(RuntimeOffset Offset, int Value)> found)
	{
		foreach (RuntimeOffset offset in Enum.GetValues<RuntimeOffset>())
		{
			yield return (offset.ToString(), Describe(layout, found, offset));
		}
	}

	/// <summary>
	/// The number of functions for each role that at least one function has.
	/// </summary>
	public static IEnumerable<(string Role, int Count)> GetHelpers(IRuntimeHelpers helpers)
	{
		foreach (HelperRole role in Enum.GetValues<HelperRole>())
		{
			int count = helpers.GetAll(role).Count;
			if (count > 0)
			{
				yield return (role.ToString(), count);
			}
		}
	}

	private static string Describe(IRuntimeLayout layout, ImmutableArray<(RuntimeOffset Offset, int Value)> found, RuntimeOffset offset)
	{
		return layout.GetStatus(offset) switch
		{
			RuntimeOffsetStatus.Proven when layout.TryGet(offset, out int value) => $"proven, {value}",
			RuntimeOffsetStatus.Contradicted => $"contradicted, found {string.Join(" and ", found.Where(f => f.Offset == offset).Select(f => f.Value).Distinct().Order())}",
			_ => "unproven",
		};
	}
}
