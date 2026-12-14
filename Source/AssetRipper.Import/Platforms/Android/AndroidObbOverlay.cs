using AssetRipper.Import.Logging;

namespace AssetRipper.Import.Platforms.Android;

/// <summary>
/// Applies the Android expansion file rule that a patch OBB updates its main OBB: when several OBB data folders hold a
/// game file with the same name, only the copy from the folder with the highest precedence is kept.
/// </summary>
/// <remarks>
/// <para>
/// The platform structure collects the primary game files of every data folder into one set keyed by file name, and
/// it keeps every copy, so two OBB files that both hold <c>level1</c> would load two collections with the same name.
/// Dependencies and resources are looked up through the data folders in order, so the folders are ordered by
/// precedence and the duplicates are removed here, which makes both kinds of lookup agree.
/// </para>
/// <para>
/// Only files inside the OBB data folders are considered; files from the APK are never removed. With fewer than two
/// OBB data folders nothing is changed.
/// </para>
/// </remarks>
public static class AndroidObbOverlay
{
	/// <summary>
	/// Removes game files that a higher-precedence OBB data folder also provides, and logs each one.
	/// </summary>
	/// <param name="files">The collected files, name to path.</param>
	/// <param name="obbDataPaths">The OBB data folders, highest precedence first.</param>
	/// <returns>The number of files removed.</returns>
	public static int RemoveShadowedFiles(HashSet<KeyValuePair<string, string>> files, IReadOnlyList<string> obbDataPaths)
	{
		if (obbDataPaths.Count < 2)
		{
			return 0;
		}

		// For each name, the best (lowest) data folder index that provides it, and the path from that folder.
		Dictionary<string, (int Rank, string Path)> winners = new(StringComparer.Ordinal);
		List<(KeyValuePair<string, string> Entry, int Rank)> obbEntries = [];
		foreach (KeyValuePair<string, string> entry in files)
		{
			int rank = GetDataPathIndex(entry.Value, obbDataPaths);
			if (rank < 0)
			{
				continue;
			}
			obbEntries.Add((entry, rank));
			if (!winners.TryGetValue(entry.Key, out (int Rank, string Path) winner) || rank < winner.Rank)
			{
				winners[entry.Key] = (rank, entry.Value);
			}
		}

		int removed = 0;
		foreach ((KeyValuePair<string, string> entry, int rank) in obbEntries)
		{
			(int winnerRank, string winnerPath) = winners[entry.Key];
			if (rank > winnerRank && files.Remove(entry))
			{
				removed++;
				Logger.Info(LogCategory.Import, $"Game file '{entry.Key}' at '{entry.Value}' is overridden by the higher-priority obb copy at '{winnerPath}'");
			}
		}

		Logger.Info(LogCategory.Import, $"Obb precedence (highest first): {string.Join(", ", obbDataPaths.Select(path => $"'{path}'"))}. {removed} overridden game file(s) skipped.");
		return removed;
	}

	/// <summary>
	/// Finds the data folder that directly or indirectly contains a path.
	/// </summary>
	/// <returns>The index of the folder in <paramref name="dataPaths"/>, or -1 when no folder contains the path.</returns>
	private static int GetDataPathIndex(string path, IReadOnlyList<string> dataPaths)
	{
		for (int i = 0; i < dataPaths.Count; i++)
		{
			string dataPath = dataPaths[i].TrimEnd('/', '\\');
			if (path.Length > dataPath.Length
				&& path.StartsWith(dataPath, StringComparison.Ordinal)
				&& path[dataPath.Length] is '/' or '\\')
			{
				return i;
			}
		}
		return -1;
	}
}
