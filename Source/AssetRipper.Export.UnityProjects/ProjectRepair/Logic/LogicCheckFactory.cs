using AssetRipper.Export.UnityProjects.ProjectRepair.Compilation;
using AssetRipper.Export.UnityProjects.ProjectRepair.Editors;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Logic;

/// <summary>
/// Creates the comparison for a project.
/// </summary>
internal static class LogicCheckFactory
{
	/// <param name="editor">The Unity editor whose class library has code. The one for the compiler has none.</param>
	/// <param name="project">What the project has for the compiler.</param>
	/// <param name="files">The project.</param>
	/// <param name="gameAssemblies">The folder with all assemblies of the game from before the repair.</param>
	public static ILogicCheck Create(UnityEditorInstallation editor, ScriptProject project, ProjectFiles files, string gameAssemblies)
	{
		return new LogicCheck(CompiledWorld.FindClassLibrary(editor.DataFolder), CompiledWorld.FindEngineLibraries(editor.DataFolder),
			[.. project.Libraries.Select(files.GetPhysicalPath)], gameAssemblies);
	}
}
