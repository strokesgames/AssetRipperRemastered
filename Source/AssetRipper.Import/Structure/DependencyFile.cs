using AssetRipper.Import.Skipping;
using AssetRipper.Import.Structure.Platforms;
using AssetRipper.IO.Files;

namespace AssetRipper.Import.Structure;

/// <summary>
/// Loads a file that another file of the game depends on.
/// </summary>
internal static class DependencyFile
{
	/// <summary>
	/// Loads the file.
	/// </summary>
	/// <returns>
	/// The file, a <see cref="FailedFile"/> if it is damaged, or null if it is damaged and one of the game files that were loaded before.
	/// </returns>
	public static FileBase? TryLoad(string path, FileSystem fileSystem, PlatformGameStructure? platformStructure, PlatformGameStructure? mixedStructure)
	{
		try
		{
			return SchemeReader.LoadFile(path, fileSystem);
		}
		catch (Exception ex) when (SkippableFailure.IsSkippable(ex))
		{
			if (IsGameFile(path, platformStructure) || IsGameFile(path, mixedStructure))
			{
				// Loading it failed before, for the same reason, so it is in the list of failed files already.
				return null;
			}
			FailedFile failedFile = new();
			failedFile.Name = fileSystem.Path.GetFileName(path);
			failedFile.FilePath = path;
			failedFile.StackTrace = ex.ToString();
			return failedFile;
		}
	}

	private static bool IsGameFile(string path, PlatformGameStructure? structure)
	{
		return structure is not null && structure.Files.Any(pair => pair.Value == path);
	}
}
