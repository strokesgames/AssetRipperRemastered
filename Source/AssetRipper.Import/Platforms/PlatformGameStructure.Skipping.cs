using AssetRipper.Import.Logging;
using AssetRipper.Import.Skipping;
using AssetRipper.IO.Files;

namespace AssetRipper.Import.Structure.Platforms;

public abstract partial class PlatformGameStructure
{
	private static SkipStep OpeningFile { get; } = new("could not be opened", "If it belongs to the game, its content is missing.");
	private static SkipStep OpeningFolder { get; } = new("could not be searched for game files", "Files in it that belong to the game are missing.");

	/// <summary>
	/// Receives the files and folders of the game that could not be opened.
	/// </summary>
	internal SkipReport Skipped { get; } = new(LogCategory.Import);

	/// <summary>
	/// Checks the type of a file. A file that cannot be opened, for example because the running game locks it, has none of the types.
	/// </summary>
	/// <param name="path">The file.</param>
	/// <param name="check">The check, which opens the file.</param>
	private bool IsFileOfType(string path, Func<string, FileSystem, bool> check)
	{
		try
		{
			return check(path, FileSystem);
		}
		catch (Exception ex) when (SkippableFailure.IsSkippable(ex))
		{
			// Each type is a check of its own, and all of them fail for the same reason.
			Skipped.AddOnce(path, OpeningFile, ex);
			return false;
		}
	}

	/// <summary>
	/// Searches a folder. A folder that cannot be read does not end the search of the others.
	/// </summary>
	/// <param name="path">The folder.</param>
	/// <param name="search">Searches the folder.</param>
	protected void SearchFolder(string path, Action<string> search)
	{
		Skipped.Try(path, null, OpeningFolder, () => search(path));
	}

	/// <summary>
	/// Reads a Unity version from a file of the game, or gets null if the file is damaged.
	/// </summary>
	/// <remarks>
	/// The file itself is reported when it is loaded, and the other files still have the version.
	/// </remarks>
	private static UnityVersion? ReadVersion(string path, Func<string, UnityVersion> read)
	{
		try
		{
			return read(path);
		}
		catch (Exception ex) when (SkippableFailure.IsSkippable(ex))
		{
			Logger.Warning(LogCategory.Import, $"The Unity version could not be read from '{path}': {ex.Message}");
			return null;
		}
	}
}
