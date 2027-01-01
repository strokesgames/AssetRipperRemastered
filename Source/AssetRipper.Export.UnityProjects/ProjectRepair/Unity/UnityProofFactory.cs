using AssetRipper.Export.UnityProjects.ProjectRepair.Compilation;
using AssetRipper.Export.UnityProjects.ProjectRepair.Editors;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Unity;

/// <summary>
/// Creates the check with Unity for a project.
/// </summary>
internal static class UnityProofFactory
{
	/// <param name="editor">The Unity editor.</param>
	/// <param name="files">The project.</param>
	/// <param name="project">What the project has for the compiler.</param>
	public static IUnityProof Create(UnityEditorInstallation editor, ProjectFiles files, ScriptProject project)
	{
		return new UnityProof(editor, files, project);
	}
}
