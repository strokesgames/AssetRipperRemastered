using AssetRipper.Export.UnityProjects.ProjectRepair.Reports;
using System.Text;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Saving;

/// <summary>
/// Puts the repaired files into the project. Nothing else in the repair writes there.
/// </summary>
/// <param name="files">The project and the repaired versions.</param>
/// <param name="repairFolder">The folder <c>AuxiliaryFiles/ProjectRepair</c>, which gets the old versions and the journal.</param>
/// <param name="move">Moves a file over another one. Only tests need another way than the default.</param>
internal sealed class ProjectWriter(ProjectFiles files, string repairFolder, Action<string, string>? move = null)
{
	/// <summary>
	/// Makes the files of the last repair look like the export wrote them, so that this repair starts from there.
	/// </summary>
	/// <remarks>
	/// The project itself does not change. A file that the last repair added cannot be taken away here, so it is empty.
	/// </remarks>
	public void StartFromExport()
	{
		foreach ((string path, byte[]? before) in RepairJournal.Read(repairFolder).FindRepaired(files, repairFolder))
		{
			files.WriteText(path, before is null ? "" : ReadText(before));
		}
	}

	/// <summary>
	/// Replaces the files of the project by their repaired versions.
	/// </summary>
	/// <remarks>
	/// If somebody has changed one of these files since the repair has read it, nothing is saved at all. The repaired scripts belong together, and
	/// the other ones may not compile with a version that nobody has looked at.
	/// </remarks>
	/// <returns>The files that changed, relative to the project.</returns>
	/// <exception cref="ProjectRepairException">One file could not be written, or somebody has changed one. Then the project is as before.</exception>
	public IReadOnlyList<string> Save()
	{
		FileTransaction transaction = new(Path.Join(files.WorkPath, "old"), move ?? Move);
		List<string> saved = [];
		try
		{
			RepairJournal journal = RepairJournal.Read(repairFolder);
			IReadOnlyDictionary<string, byte[]?> repaired = journal.FindRepaired(files, repairFolder);
			Dictionary<string, RepairedFile> entries = journal.Files.DistinctBy(file => file.Path, StringComparer.Ordinal).ToDictionary(file => file.Path, StringComparer.Ordinal);
			List<(string Path, byte[]? Content)> changes = [];
			List<string> edited = [];
			foreach (string path in files.Changed)
			{
				string projectPath = Path.Join(files.ProjectPath, path);
				byte[]? now = File.Exists(projectPath) ? File.ReadAllBytes(projectPath) : null;
				if (!files.IsUnchangedInProject(path, now))
				{
					edited.Add(path);
					continue;
				}
				byte[]? before = repaired.TryGetValue(path, out byte[]? exported) ? exported : now;
				string text = files.ReadText(path);
				// The old bytes are better than the same text, because they can have a byte order mark.
				byte[]? after = before is not null && ReadText(before) == text ? before : before is null && text.Length == 0 ? null : new UTF8Encoding(false).GetBytes(text);
				if (now is null ? after is null : after is not null && now.AsSpan().SequenceEqual(after))
				{
					continue;
				}

				string beforePath = Path.Join(repairFolder, RepairJournal.BeforeFolder, path);
				if (after is null || before is not null && ReferenceEquals(after, before))
				{
					entries.Remove(path);
					transaction.Delete(beforePath);
				}
				else
				{
					entries[path] = new RepairedFile(path, before is null ? null : RepairJournal.GetHash(before), RepairJournal.GetHash(after));
					if (before is not null)
					{
						transaction.Write(beforePath, before);
					}
				}
				changes.Add((path, after));
			}
			if (edited.Count > 0)
			{
				throw new ProjectRepairException($"{RepairMessage.Count(edited.Count, "script was", "scripts were")} changed or deleted by somebody else during the repair, so nothing was saved and the project is as it was: {RepairMessage.List(edited)}. Start the repair again. It leaves scripts alone that are not what the export wrote.");
			}
			if (changes.Count == 0)
			{
				return [];
			}

			// The journal comes before the project. If the program ends in between, a file that is not replaced yet is simply still the exported one.
			RepairJournal next = new([.. entries.Values.OrderBy(file => file.Path, StringComparer.Ordinal)]);
			transaction.Write(Path.Join(repairFolder, RepairJournal.FileName), next.ToBytes());
			foreach ((string path, byte[]? content) in changes)
			{
				string projectPath = Path.Join(files.ProjectPath, path);
				if (content is null)
				{
					transaction.Delete(projectPath);
				}
				else
				{
					transaction.Write(projectPath, content);
				}
				saved.Add(path);
			}
		}
		catch (ProjectRepairException)
		{
			transaction.Cancel();
			throw;
		}
		catch (Exception exception)
		{
			transaction.Cancel();
			throw CreateException(exception, transaction.Current);
		}

		try
		{
			transaction.Commit();
		}
		catch (Exception exception)
		{
			throw CreateException(exception, transaction.Current);
		}
		return saved;
	}

	/// <param name="exception">What went wrong.</param>
	/// <param name="path">The file where it went wrong, or null. The system often says nothing about that.</param>
	private ProjectRepairException CreateException(Exception exception, string? path)
	{
		string? file = path is null ? null : files.GetRelativePath(path) ?? Path.GetFileName(path);
		string place = file is null ? "" : $" at {file}{(IsReadOnly(path!) ? ", which is read-only" : "")}";
		return new ProjectRepairException($"The repaired scripts could not be saved{place}, so the project is as before: {exception.Message}", exception);
	}

	private static bool IsReadOnly(string path)
	{
		return File.Exists(path) && File.GetAttributes(path).HasFlag(FileAttributes.ReadOnly);
	}

	private static void Move(string source, string destination)
	{
		File.Move(source, destination, true);
	}

	/// <summary>
	/// Reads a text like <see cref="File.ReadAllText(string)"/>, which does not show a byte order mark.
	/// </summary>
	private static string ReadText(byte[] content)
	{
		using StreamReader reader = new(new MemoryStream(content), Encoding.UTF8, true);
		return reader.ReadToEnd();
	}
}
