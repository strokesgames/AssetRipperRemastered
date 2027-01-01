using AssetRipper.Export.Configuration;
using AssetRipper.Export.UnityProjects.ProjectRepair.Editors;
using AssetRipper.Export.UnityProjects.ProjectRepair.Reports;
using AssetRipper.Import.Logging;
using AssetRipper.Processing;
using System.Diagnostics;

namespace AssetRipper.Export.UnityProjects.ProjectRepair;

/// <summary>
/// Repairs the scripts of an exported project until they compile, and checks that they still do the same.
/// </summary>
/// <param name="gameData">The loaded game that the project was exported from.</param>
/// <param name="settings">The settings of the export. Those that change the text of scripts have to be the same.</param>
public sealed class ProjectRepairer(GameData gameData, FullConfiguration settings)
{
	/// <summary>
	/// The compiler, the repairs and the checks.
	/// </summary>
	internal ProjectRepairParts Parts { get; init; } = ProjectRepairParts.Default;

	/// <summary>
	/// Repairs the project.
	/// </summary>
	/// <remarks>
	/// The project changes only at the very end. After a failure or a cancel it is as before.
	/// </remarks>
	/// <param name="options">The project and the editor.</param>
	/// <param name="control">Pauses and cancels the repair and gets its progress, or null.</param>
	/// <returns>What was done. A failure of the repair is a result too and not an exception.</returns>
	/// <exception cref="OperationCanceledException">The repair was cancelled through <paramref name="control"/>.</exception>
	public ProjectRepairResult Repair(ProjectRepairOptions options, ExportControl? control = null)
	{
		control?.Checkpoint();
		long start = Stopwatch.GetTimestamp();
		UnityEditorInstallation? editor = null;
		try
		{
			CheckProject(options.ExportPath);
			UnityEditorChoice choice = Parts.FindEditor.Invoke(gameData.ProjectVersion, options.EditorPath);
			editor = choice.Editor ?? throw new ProjectRepairException(choice.Problem ?? $"The editor of Unity {gameData.ProjectVersion} is not installed.");
			Logger.Info(LogCategory.Export, $"Repairing the scripts of the project with the compiler of Unity {editor.Version}...");
			using RepairRun run = new(gameData, settings, Parts, options, editor, control);
			ProjectRepairResult result = run.Repair(choice.IsOtherVersion, start);
			Logger.Info(LogCategory.Export, $"Project repair: {result.Message}");
			return result;
		}
		catch (OperationCanceledException)
		{
			Logger.Info(LogCategory.Export, "The repair was cancelled. The project is as before.");
			throw;
		}
		catch (ProjectRepairException exception)
		{
			return CreateFailure(exception, exception.Message, options, editor);
		}
		catch (Exception exception)
		{
			return CreateFailure(exception, $"The repair failed, and the project is as before: {exception.Message}", options, editor);
		}
	}

	private ProjectRepairResult CreateFailure(Exception exception, string message, ProjectRepairOptions options, UnityEditorInstallation? editor)
	{
		Logger.Error(LogCategory.Export, "The project was not repaired.", exception);
		return ProjectRepairResult.NotRun(PathCleaner.Create(options.ExportPath, editor?.Folder).Clean(message), gameData.ProjectVersion.ToString());
	}

	private void CheckProject(string exportPath)
	{
		if (string.IsNullOrWhiteSpace(exportPath) || !Directory.Exists(Path.Join(exportPath, RepairRun.ProjectFolder, "Assets")))
		{
			throw new ProjectRepairException($"This folder is no export: there is no folder {RepairRun.ProjectFolder} with a Unity project in it. Choose the folder that was given to the export.");
		}
		if (!gameData.AssemblyManager.IsSet)
		{
			throw new ProjectRepairException("The loaded game has no scripts, so there is nothing to repair.");
		}
	}
}
