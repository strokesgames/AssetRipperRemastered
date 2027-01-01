using AssetRipper.Export.UnityProjects.ProjectRepair.Compilation;
using AssetRipper.Export.UnityProjects.ProjectRepair.Editors;
using AssetRipper.Export.UnityProjects.ProjectRepair.Logic;
using AssetRipper.Export.UnityProjects.ProjectRepair.Repairs;
using AssetRipper.Export.UnityProjects.ProjectRepair.Unity;

namespace AssetRipper.Export.UnityProjects.ProjectRepair;

/// <summary>
/// The parts that <see cref="ProjectRepairer"/> puts together. Tests give their own, so they need no Unity editor.
/// </summary>
/// <param name="FindEditor">Finds the editor for a version, or for a path that somebody gave.</param>
/// <param name="CreateCompiler">Creates the compiler for an editor, a project, and the folder with the assemblies of the game.</param>
/// <param name="Repairs">All repairs.</param>
/// <param name="CreateLogicCheck">Creates the comparison of the methods.</param>
/// <param name="CreateUnityProof">Creates the check with Unity.</param>
internal sealed record ProjectRepairParts(
	Func<UnityVersion, string?, UnityEditorChoice> FindEditor,
	Func<UnityEditorInstallation, ProjectFiles, string, IScriptCompiler> CreateCompiler,
	IReadOnlyList<IScriptRepair> Repairs,
	Func<UnityEditorInstallation, ScriptProject, ProjectFiles, string, ILogicCheck> CreateLogicCheck,
	Func<UnityEditorInstallation, ProjectFiles, ScriptProject, IUnityProof> CreateUnityProof)
{
	/// <summary>
	/// The real parts.
	/// </summary>
	public static ProjectRepairParts Default { get; } = new(
		UnityEditorFinder.Find,
		ScriptCompilerFactory.Create,
		ScriptRepairs.All,
		LogicCheckFactory.Create,
		UnityProofFactory.Create);
}
