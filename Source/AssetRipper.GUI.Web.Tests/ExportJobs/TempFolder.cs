using System.Security.Cryptography;

namespace AssetRipper.GUI.Web.Tests.ExportJobs;

/// <summary>
/// A unique folder under the system temporary folder, deleted with everything in it on dispose.
/// </summary>
internal sealed class TempFolder : IDisposable
{
	/// <summary>
	/// The full path of the folder.
	/// </summary>
	public string FullName { get; }

	public TempFolder(string name)
	{
		FullName = Path.Combine(Path.GetTempPath(), "AssetRipperTests", $"{name}_{Guid.NewGuid():N}");
		Directory.CreateDirectory(FullName);
	}

	/// <summary>
	/// Lists the names of the folder's direct children, sorted and separated by '|'.
	/// </summary>
	public string ListEntries()
	{
		string[] names = Directory.EnumerateFileSystemEntries(FullName).Select(Path.GetFileName).OfType<string>().ToArray();
		Array.Sort(names, StringComparer.Ordinal);
		return string.Join('|', names);
	}

	/// <summary>
	/// Describes every file and folder below <paramref name="directory"/> with each file's content hash and write time,
	/// so two descriptions are equal only if nothing was added, removed or changed.
	/// </summary>
	public static string Describe(string directory)
	{
		if (!Directory.Exists(directory))
		{
			return "<missing>";
		}
		List<string> lines = [];
		foreach (string entry in Directory.EnumerateFileSystemEntries(directory, "*", SearchOption.AllDirectories))
		{
			string relative = Path.GetRelativePath(directory, entry).Replace('\\', '/');
			if (File.Exists(entry))
			{
				string hash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(entry)));
				lines.Add($"{relative} {hash} {File.GetLastWriteTimeUtc(entry).Ticks}");
			}
			else
			{
				lines.Add($"{relative}/");
			}
		}
		lines.Sort(StringComparer.Ordinal);
		return string.Join('\n', lines);
	}

	public void Dispose()
	{
		if (Directory.Exists(FullName))
		{
			Directory.Delete(FullName, true);
		}
	}
}
