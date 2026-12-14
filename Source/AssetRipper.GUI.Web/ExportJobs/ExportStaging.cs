using AssetRipper.Import.Logging;

namespace AssetRipper.GUI.Web.ExportJobs;

/// <summary>
/// A staging folder next to an export destination, so an export never writes into the destination itself.
/// </summary>
/// <remarks>
/// The staging folder is a sibling of the destination named <c>&lt;name&gt;.partial-&lt;random&gt;</c>, so moving it into place
/// is a rename on the same volume. <see cref="Commit"/> replaces the destination only after the export is complete, and
/// <see cref="Discard"/> removes the staging folder without touching the destination. Nothing outside the destination's
/// parent folder is changed, except missing parent folders, which are created like the export always did and removed
/// again by <see cref="Discard"/> if they are still empty.
/// </remarks>
public sealed class ExportStaging
{
	private const int MoveAttempts = 5;
	private static readonly TimeSpan MoveRetryDelay = TimeSpan.FromMilliseconds(200);

	/// <summary>
	/// Folders that did not exist before <see cref="Create(string)"/>, deepest first.
	/// </summary>
	private readonly List<string> createdDirectories;

	/// <summary>
	/// The full path of the export destination.
	/// </summary>
	public string Destination { get; }

	/// <summary>
	/// The full path of the staging folder the export writes into.
	/// </summary>
	public string StagingPath { get; }

	/// <summary>
	/// True if the destination was a folder with content when the staging folder was created.
	/// </summary>
	/// <remarks>
	/// The caller asks for consent to replace that content before the export starts. Content that appears during the
	/// export was not covered by that consent, so <see cref="Commit"/> refuses to replace it.
	/// </remarks>
	public bool DestinationHadContent { get; }

	private ExportStaging(string destination, string stagingPath, List<string> createdDirectories, bool destinationHadContent)
	{
		Destination = destination;
		StagingPath = stagingPath;
		this.createdDirectories = createdDirectories;
		DestinationHadContent = destinationHadContent;
	}

	/// <summary>
	/// Creates an empty staging folder for <paramref name="destination"/>.
	/// </summary>
	/// <param name="destination">The export destination. It does not have to exist.</param>
	/// <exception cref="IOException">The destination is a file or a root folder, or the staging folder cannot be created.</exception>
	public static ExportStaging Create(string destination)
	{
		string fullPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(destination));
		string? parent = Path.GetDirectoryName(fullPath);
		string name = Path.GetFileName(fullPath);
		if (string.IsNullOrEmpty(parent) || name.Length == 0)
		{
			throw new IOException($"Cannot export into '{fullPath}' because it has no parent folder to hold the staging folder.");
		}
		if (File.Exists(fullPath))
		{
			throw new IOException($"Cannot export into '{fullPath}' because it is a file.");
		}

		List<string> created = [];
		for (string? directory = parent; directory is not null && !Directory.Exists(directory); directory = Path.GetDirectoryName(directory))
		{
			created.Add(directory);
		}
		Directory.CreateDirectory(parent);

		string stagingPath = GetUniqueSiblingPath(fullPath, "partial");
		Directory.CreateDirectory(stagingPath);
		return new ExportStaging(fullPath, stagingPath, created, IsNonEmptyDirectory(fullPath));
	}

	/// <summary>
	/// Moves the staging folder into place, replacing the destination.
	/// </summary>
	/// <remarks>
	/// The previous destination is first renamed to a sibling backup and only deleted once the staging folder is in place,
	/// so a failed move leaves the previous destination as it was. On failure the staging folder is kept.
	/// </remarks>
	/// <exception cref="IOException">The destination could not be replaced.</exception>
	public void Commit()
	{
		if (File.Exists(Destination))
		{
			throw new IOException($"'{Destination}' is a file, so it was not replaced.");
		}
		if (!Directory.Exists(Destination))
		{
			MoveDirectory(StagingPath, Destination);
			return;
		}
		if (!DestinationHadContent && IsNonEmptyDirectory(Destination))
		{
			throw new IOException($"Files were added to '{Destination}' during the export, so it was not replaced.");
		}

		string backup = GetUniqueSiblingPath(Destination, "old");
		MoveDirectory(Destination, backup);
		try
		{
			MoveDirectory(StagingPath, Destination);
		}
		catch
		{
			RestoreBackup(backup);
			throw;
		}

		try
		{
			Directory.Delete(backup, true);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			Logger.Warning(LogCategory.Export, $"The previous contents of '{Destination}' were moved to '{backup}', which could not be deleted: {ex.Message}");
		}
	}

	/// <summary>
	/// Deletes the staging folder, and the parent folders that <see cref="Create(string)"/> created if they are still empty.
	/// The destination is not touched.
	/// </summary>
	/// <exception cref="IOException">The staging folder could not be deleted completely.</exception>
	public void Discard()
	{
		if (Directory.Exists(StagingPath))
		{
			Directory.Delete(StagingPath, true);
		}
		foreach (string directory in createdDirectories)
		{
			try
			{
				// Not recursive, so a folder that is not empty is never deleted.
				Directory.Delete(directory, false);
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
			{
				break;
			}
		}
	}

	private void RestoreBackup(string backup)
	{
		try
		{
			MoveDirectory(backup, Destination);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			Logger.Error(LogCategory.Export, $"The previous contents of '{Destination}' are in '{backup}' and could not be moved back: {ex.Message}");
		}
	}

	private static void MoveDirectory(string source, string destination)
	{
		for (int attempt = 1; ; attempt++)
		{
			try
			{
				Directory.Move(source, destination);
				return;
			}
			catch (Exception ex) when (attempt < MoveAttempts && ex is IOException or UnauthorizedAccessException)
			{
				// Virus scanners and search indexers briefly open new files, which blocks renaming the folder that holds them.
				Thread.Sleep(MoveRetryDelay);
			}
		}
	}

	private static string GetUniqueSiblingPath(string path, string tag)
	{
		while (true)
		{
			string candidate = $"{path}.{tag}-{Guid.NewGuid().ToString("N")[..8]}";
			if (!Directory.Exists(candidate) && !File.Exists(candidate))
			{
				return candidate;
			}
		}
	}

	private static bool IsNonEmptyDirectory(string path)
	{
		return Directory.Exists(path) && Directory.EnumerateFileSystemEntries(path).Any();
	}
}
