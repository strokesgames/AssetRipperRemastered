using AssetRipper.IO.Files;

namespace AssetRipper.Import.Platforms.Android;

/// <summary>
/// Puts main OBB files before patch OBB files in a list of paths to load.
/// </summary>
/// <remarks>
/// The loader lets later OBB files override earlier ones. File dialogs return multiple selections in no reliable
/// order, so this makes a patch OBB override its main OBB however the files were picked. Only paths whose names
/// follow <c>[main|patch].&lt;versionCode&gt;.&lt;packageName&gt;.obb</c> move, and only among the positions those
/// paths already hold; every other path keeps its position. With fewer than two such paths the input is returned
/// unchanged.
/// </remarks>
public static class AndroidObbLoadOrder
{
	/// <summary>
	/// Reorders the OBB paths so that every main file comes before every patch file.
	/// </summary>
	/// <param name="paths">The paths to load.</param>
	/// <param name="fileSystem">The file system, used only to take file names from the paths.</param>
	/// <returns>The paths in load order.</returns>
	public static IReadOnlyList<string> Arrange(IEnumerable<string> paths, FileSystem fileSystem)
	{
		string[] result = paths.ToArray();

		List<int> slots = [];
		List<(ObbRole Role, string Path)> obbs = [];
		for (int i = 0; i < result.Length; i++)
		{
			if (ObbFileName.TryParse(fileSystem.Path.GetFileName(result[i]), out ObbFileName name))
			{
				slots.Add(i);
				obbs.Add((name.Role, result[i]));
			}
		}

		if (obbs.Count < 2)
		{
			return result;
		}

		// OrderBy is stable, so files with the same role keep their relative order.
		string[] ordered = obbs.OrderBy(obb => obb.Role).Select(obb => obb.Path).ToArray();
		for (int i = 0; i < slots.Count; i++)
		{
			result[slots[i]] = ordered[i];
		}
		return result;
	}
}
