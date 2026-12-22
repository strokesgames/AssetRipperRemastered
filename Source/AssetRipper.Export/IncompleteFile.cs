using AssetRipper.Import.Logging;
using AssetRipper.IO.Files;

namespace AssetRipper.Export;

/// <summary>
/// Deletes a file that an export is writing unless <see cref="Complete"/> is called.
/// </summary>
/// <remarks>
/// An export goes on after an asset that throws, so an empty or truncated file would stay in the result. A Unity project
/// would import it as a broken asset, and a Unity package would ship it with a made-up GUID.
/// Create an instance only when the file at the path belongs to the caller: because the name was not taken before, or because
/// the caller has replaced its content already. Close the file before the instance is disposed, or Windows refuses to delete it.
/// </remarks>
public sealed class IncompleteFile : IDisposable
{
	private readonly string path;
	private readonly FileSystem fileSystem;
	private bool completed;

	/// <summary>
	/// Starts watching a file, which does not have to exist yet.
	/// </summary>
	public IncompleteFile(string path, FileSystem fileSystem)
	{
		this.path = path;
		this.fileSystem = fileSystem;
	}

	/// <summary>
	/// Keeps the file, because everything that belongs to it was written.
	/// </summary>
	public void Complete()
	{
		completed = true;
	}

	/// <summary>
	/// Deletes the file if it exists and was not completed.
	/// </summary>
	public void Dispose()
	{
		if (completed)
		{
			return;
		}
		try
		{
			if (fileSystem.File.Exists(path))
			{
				fileSystem.File.Delete(path);
			}
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			// The exception that ended the export of the file must not be replaced by this one.
			Logger.Warning(LogCategory.Export, $"Could not delete the incomplete file '{path}': {ex.Message}");
		}
	}
}
