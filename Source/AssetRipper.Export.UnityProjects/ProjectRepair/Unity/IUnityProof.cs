using AssetRipper.Export.UnityProjects.ProjectRepair.Compilation;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Unity;

/// <summary>
/// Finds out if Unity accepts a project.
/// </summary>
internal interface IUnityProof
{
	/// <summary>
	/// Checks the libraries of the project without Unity.
	/// </summary>
	/// <param name="control">Pauses and cancels the work and gets its progress, or null.</param>
	/// <returns>What Unity would refuse for sure, one sentence each.</returns>
	/// <exception cref="OperationCanceledException">The work was cancelled through <paramref name="control"/>.</exception>
	IReadOnlyList<string> CheckLibraries(ExportControl? control);

	/// <summary>
	/// What looks wrong with the libraries but does not have to be, one sentence each. <see cref="CheckLibraries"/> finds it.
	/// </summary>
	IReadOnlyList<string> LibraryNotes => [];

	/// <summary>
	/// Starts Unity with a copy of the scripts and libraries.
	/// </summary>
	/// <remarks>
	/// This runs the parts of the game that are made for the editor, so it needs the consent of the person at the computer.
	/// </remarks>
	/// <param name="project">What the project has for the compiler.</param>
	/// <param name="control">Pauses and cancels the work and gets its progress, or null.</param>
	/// <exception cref="OperationCanceledException">The work was cancelled through <paramref name="control"/>.</exception>
	UnityProofResult Run(ScriptProject project, ExportControl? control);
}
