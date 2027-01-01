namespace AssetRipper.Export.UnityProjects.ProjectRepair.Compilation;

/// <summary>
/// Compiles the scripts of a project like Unity does, without Unity.
/// </summary>
internal interface IScriptCompiler
{
	/// <summary>
	/// The project as it was read the last time.
	/// </summary>
	ScriptProject Project { get; }

	/// <summary>
	/// Reads the project again, after an assembly definition, a <c>csc.rsp</c> or the manifest changed.
	/// </summary>
	void ReadProjectAgain();

	/// <summary>
	/// Compiles assemblies, those that others need first.
	/// </summary>
	/// <remarks>
	/// An assembly that others need and that has no library yet is replaced by the game's own library.
	/// </remarks>
	/// <param name="assemblies">The names of the assemblies, or null for all.</param>
	/// <param name="control">Pauses and cancels the work and gets its progress, or null.</param>
	/// <returns>The results by the name of the assembly.</returns>
	/// <exception cref="ScriptCompilerException">The compiler could not be started, or it ended without saying what is wrong.</exception>
	/// <exception cref="OperationCanceledException">The work was cancelled through <paramref name="control"/>.</exception>
	IReadOnlyDictionary<string, AssemblyCompilation> Compile(IReadOnlyCollection<string>? assemblies, ExportControl? control);

	/// <summary>
	/// Uses what Unity has made of the project: the real assemblies of its packages. A reference that differs from Unity's is logged.
	/// </summary>
	/// <param name="shadowProject">The copy of the project that Unity opened.</param>
	void UseUnityResults(string shadowProject);
}
