using AssetRipper.Import.Logging;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Saving;

/// <summary>
/// Changes several files, or none of them.
/// </summary>
/// <remarks>
/// Every new file is written completely beside the old one before the first one is replaced. That takes the space on the disk, so what can
/// go wrong after that is only a file that another program holds open. Then the files that were replaced already are put back.
/// </remarks>
/// <param name="backupFolder">A folder for copies of the old files.</param>
/// <param name="move">Moves a file over another one, <see cref="File.Move(string, string, bool)"/>.</param>
internal sealed class FileTransaction(string backupFolder, Action<string, string> move)
{
	private const string NewExtension = ".repair";

	private readonly List<Step> steps = [];

	/// <summary>
	/// The file that was worked on last, or null. After an exception it is the one with the problem.
	/// </summary>
	public string? Current { get; private set; }

	/// <summary>
	/// Prepares a file that is written.
	/// </summary>
	public void Write(string path, byte[] content)
	{
		Current = path;
		string folder = Path.GetDirectoryName(path)!;
		Directory.CreateDirectory(folder);
		// It has a short name of its own, because the name of a script can be as long as the system allows.
		Step step = new(path, Path.Join(folder, $"{steps.Count}{NewExtension}"), BackUp(path));
		// The step comes first, so that a file that only came half onto the disk is deleted again.
		steps.Add(step);
		File.WriteAllBytes(step.NewPath!, content);
	}

	/// <summary>
	/// Prepares a file that is deleted.
	/// </summary>
	public void Delete(string path)
	{
		Current = path;
		if (File.Exists(path))
		{
			steps.Add(new Step(path, null, BackUp(path)));
		}
	}

	/// <summary>
	/// Replaces and deletes all files.
	/// </summary>
	/// <exception cref="Exception">One of them could not be replaced. All of them are as before.</exception>
	public void Commit()
	{
		int done = 0;
		try
		{
			foreach (Step step in steps)
			{
				Current = step.Path;
				if (step.NewPath is null)
				{
					File.Delete(step.Path);
				}
				else
				{
					move.Invoke(step.NewPath, step.Path);
				}
				done++;
			}
		}
		catch
		{
			PutBack(done);
			throw;
		}
	}

	/// <summary>
	/// Forgets everything that was prepared.
	/// </summary>
	public void Cancel()
	{
		PutBack(0);
	}

	private string? BackUp(string path)
	{
		if (!File.Exists(path))
		{
			return null;
		}
		Directory.CreateDirectory(backupFolder);
		string backup = Path.Join(backupFolder, $"{steps.Count}");
		// A copy would also be read-only if the file is, and then nobody could delete it afterwards.
		File.WriteAllBytes(backup, File.ReadAllBytes(path));
		return backup;
	}

	private void PutBack(int done)
	{
		for (int i = steps.Count - 1; i >= 0; i--)
		{
			Step step = steps[i];
			try
			{
				if (step.NewPath is not null)
				{
					File.Delete(step.NewPath);
				}
				if (i >= done)
				{
					continue;
				}
				if (step.BackupPath is null)
				{
					File.Delete(step.Path);
				}
				else
				{
					File.Copy(step.BackupPath, step.Path, true);
				}
			}
			catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
			{
				Logger.Error(LogCategory.Export, $"{step.Path} could not be put back.", exception);
			}
		}
		steps.Clear();
	}

	/// <param name="Path">The file.</param>
	/// <param name="NewPath">Its new version, or null if it is deleted.</param>
	/// <param name="BackupPath">A copy of the old version, or null if there is none.</param>
	private sealed record Step(string Path, string? NewPath, string? BackupPath);
}
