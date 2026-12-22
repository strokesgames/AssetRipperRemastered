namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

/// <summary>
/// Describes for the export report what was found out about the runtime of a game.
/// </summary>
internal static class RuntimeSummary
{
	/// <summary>
	/// One line for each offset of the runtime's structures: the place in the structure and how certain it is.
	/// </summary>
	public static IEnumerable<(string Offset, string Status)> GetOffsets(GameRuntime runtime)
	{
		foreach (RuntimeOffset offset in Enum.GetValues<RuntimeOffset>())
		{
			yield return (offset.ToString(), Describe(runtime, offset));
		}
	}

	/// <summary>
	/// The number of functions for each role that at least one function has.
	/// </summary>
	public static IEnumerable<(string Role, int Count)> GetHelpers(GameRuntime runtime)
	{
		foreach (HelperRole role in Enum.GetValues<HelperRole>())
		{
			int count = runtime.Helpers.GetAll(role).Count;
			if (count > 0)
			{
				yield return (role.ToString(), count);
			}
		}
	}

	private static string Describe(GameRuntime runtime, RuntimeOffset offset)
	{
		return runtime.Layout.GetStatus(offset) switch
		{
			RuntimeOffsetStatus.Proven when runtime.Layout.TryGet(offset, out int value) => $"proven, {value}",
			RuntimeOffsetStatus.Contradicted => $"contradicted, found {string.Join(" and ", runtime.FoundOffsets.Where(f => f.Offset == offset).Select(f => f.Value).Distinct().Order())}",
			_ => "unproven",
		};
	}
}
