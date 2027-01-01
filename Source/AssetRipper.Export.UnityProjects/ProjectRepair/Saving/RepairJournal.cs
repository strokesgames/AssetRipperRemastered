using AssetRipper.Import.Logging;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Saving;

/// <summary>
/// Which files of a project are repaired versions, so that the next repair can start from what the export wrote.
/// </summary>
/// <param name="Files">The files.</param>
internal sealed record RepairJournal([property: JsonPropertyName("files")] IReadOnlyList<RepairedFile> Files)
{
	/// <summary>
	/// The name of the file in the folder of the repair.
	/// </summary>
	public const string FileName = "RepairJournal.json";

	/// <summary>
	/// The folder with the files as the export wrote them, beside the journal.
	/// </summary>
	public const string BeforeFolder = "Before";

	/// <summary>
	/// The journal of a project that was never repaired.
	/// </summary>
	public static RepairJournal Empty { get; } = new([]);

	/// <summary>
	/// Reads the journal of the last repair.
	/// </summary>
	/// <param name="repairFolder">The folder <c>AuxiliaryFiles/ProjectRepair</c>.</param>
	/// <returns>The journal. It is empty if there is none, or if it cannot be read.</returns>
	public static RepairJournal Read(string repairFolder)
	{
		string path = Path.Join(repairFolder, FileName);
		if (!File.Exists(path))
		{
			return Empty;
		}
		try
		{
			RepairJournal? journal = JsonSerializer.Deserialize(File.ReadAllText(path), RepairJournalJsonContext.Default.RepairJournal);
			return journal?.Files is null ? Empty : journal;
		}
		catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
		{
			// Without the journal, repaired files look like files that somebody changed, and they stay as they are.
			Logger.Warning(LogCategory.Export, $"The journal of the last repair could not be read: {exception.Message}");
			return Empty;
		}
	}

	/// <summary>
	/// The content of the file.
	/// </summary>
	public byte[] ToBytes()
	{
		return JsonSerializer.SerializeToUtf8Bytes(this, RepairJournalJsonContext.Default.RepairJournal);
	}

	/// <summary>
	/// The hash of a file as the journal has it.
	/// </summary>
	public static string GetHash(byte[] content)
	{
		return Convert.ToHexStringLower(SHA256.HashData(content));
	}

	/// <summary>
	/// Finds the files of the project that are still exactly what the last repair wrote.
	/// </summary>
	/// <param name="files">The project.</param>
	/// <param name="repairFolder">The folder of the journal.</param>
	/// <returns>The files with their content from before that repair, or null for a file that the repair added.</returns>
	public IReadOnlyDictionary<string, byte[]?> FindRepaired(ProjectFiles files, string repairFolder)
	{
		Dictionary<string, byte[]?> repaired = new(StringComparer.Ordinal);
		foreach (RepairedFile file in Files)
		{
			try
			{
				// This refuses a path that leaves the project, which only a journal has that somebody made up.
				string? path = files.GetRelativePath(files.GetPhysicalPath(file.Path));
				string projectPath = Path.Join(files.ProjectPath, path);
				if (path is null || !File.Exists(projectPath) || GetHash(File.ReadAllBytes(projectPath)) != file.After)
				{
					continue;
				}
				byte[]? before = file.Before is null ? null : File.ReadAllBytes(Path.Join(repairFolder, BeforeFolder, path));
				if (before is null || GetHash(before) == file.Before)
				{
					repaired[path] = before;
				}
			}
			catch (Exception exception) when (exception is ArgumentException or IOException or UnauthorizedAccessException)
			{
				Logger.Warning(LogCategory.Export, $"What the export wrote for {file.Path} is gone: {exception.Message}");
			}
		}
		return repaired;
	}
}
