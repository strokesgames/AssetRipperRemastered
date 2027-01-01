namespace AssetRipper.Export.UnityProjects.ProjectRepair.Logic;

/// <summary>
/// Compares the methods of the compiled scripts with the ones of the game. No code of the game runs for that.
/// </summary>
internal interface ILogicCheck
{
	/// <summary>
	/// Compares all methods of some assemblies.
	/// </summary>
	/// <param name="assemblies">The assemblies. All of them compiled.</param>
	/// <param name="control">Pauses and cancels the work and gets its progress, or null.</param>
	/// <returns>One answer for each method that has a body on one of the two sides.</returns>
	/// <exception cref="OperationCanceledException">The work was cancelled through <paramref name="control"/>.</exception>
	IReadOnlyList<MethodLogic> Check(IReadOnlyList<LogicQuestion> assemblies, ExportControl? control);
}
