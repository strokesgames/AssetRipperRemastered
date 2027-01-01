using AssetRipper.Export.UnityProjects.ProjectRepair.Compilation;
using AssetRipper.Export.UnityProjects.ProjectRepair.Editors;
using AssetRipper.Import.Logging;
using AssetRipper.IO.Files;
using System.ComponentModel;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Unity;

/// <summary>
/// Checks the libraries of a project with the tools of an editor and lets the editor open a copy of the scripts.
/// </summary>
/// <param name="editor">The Unity editor.</param>
/// <param name="files">The project.</param>
/// <param name="project">What the project has for the compiler.</param>
internal sealed class UnityProof(UnityEditorInstallation editor, ProjectFiles files, ScriptProject project) : IUnityProof
{
	private ShadowProject? shadow;

	/// <inheritdoc/>
	public IReadOnlyList<string> LibraryNotes { get; private set; } = [];

	/// <inheritdoc/>
	public IReadOnlyList<string> CheckLibraries(ExportControl? control)
	{
		LibraryCheck check = new(editor, files, project, MovedFromTool.Find(editor.DataFolder));
		IReadOnlyList<string> refusals = check.Check(control);
		LibraryNotes = check.Notes;
		foreach (string note in LibraryNotes)
		{
			Logger.Warning(LogCategory.Export, note);
		}
		return refusals;
	}

	/// <inheritdoc/>
	public UnityProofResult Run(ScriptProject project, ExportControl? control)
	{
		control?.Checkpoint();
		CancellationToken token = control?.CancellationToken ?? CancellationToken.None;
		try
		{
			shadow ??= new ShadowProject(files, ChooseFolder(project));
			shadow.Write(project, editor.Version, token);
			List<string> assemblies = [.. project.Assemblies.Where(assembly => assembly.Sources.Count > 0).Select(assembly => assembly.Name)];
			Logger.Info(LogCategory.Export, $"Unity {editor.Version} opens a copy of the scripts in {shadow.Folder}");
			UnityProofResult result = new UnityRun(editor.Program, shadow, UnityRunTimes.Default).Run(assemblies, token);
			control?.Checkpoint();
			return result;
		}
		catch (OperationCanceledException)
		{
			DeleteShadow();
			throw;
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or Win32Exception)
		{
			Logger.Error(LogCategory.Export, "Unity could not check the scripts.", exception);
			return new UnityProofResult(UnityProofState.CouldNotCheck, exception.Message, [], [], shadow?.Folder);
		}
	}

	/// <summary>
	/// Beside the other files of the repair, or in the temporary folder if the paths would be too long for Windows.
	/// </summary>
	private string ChooseFolder(ScriptProject project)
	{
		string folder = Path.Join(Path.GetDirectoryName(files.WorkPath), "Unity");
		return ShadowProject.Fits(folder, project) ? folder : LocalFileSystem.Instance.Directory.CreateTemporary();
	}

	private void DeleteShadow()
	{
		try
		{
			if (shadow is not null && Directory.Exists(shadow.Folder))
			{
				Directory.Delete(shadow.Folder, true);
			}
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			Logger.Warning(LogCategory.Export, $"{shadow?.Folder} could not be deleted: {exception.Message}");
		}
	}
}
