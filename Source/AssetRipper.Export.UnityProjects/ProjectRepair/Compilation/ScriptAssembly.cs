namespace AssetRipper.Export.UnityProjects.ProjectRepair.Compilation;

/// <summary>
/// An assembly with source in the project.
/// </summary>
/// <param name="Name">Its name.</param>
/// <param name="DefinitionFile">Its <c>.asmdef</c> file, relative to the project, or null for the assemblies that Unity defines, such as <c>Assembly-CSharp</c>.</param>
/// <param name="Sources">Its scripts, relative to the project.</param>
/// <param name="References">The assemblies with source that it may use.</param>
/// <param name="FrameworkLibraries">Additional libraries of the editor's framework, such as <c>Mono.Security.dll</c>, from the <c>csc.rsp</c> that the repair wrote.</param>
/// <param name="AllowsUnsafeCode">Whether it may have unsafe code.</param>
internal sealed record ScriptAssembly(string Name, string? DefinitionFile, IReadOnlyList<string> Sources, IReadOnlyList<string> References, IReadOnlyList<string> FrameworkLibraries, bool AllowsUnsafeCode)
{
	/// <summary>
	/// The assemblies among <see cref="ScriptProject.Packages"/> that it may use.
	/// </summary>
	public IReadOnlyList<string> PackageReferences { get; init; } = [];
}
