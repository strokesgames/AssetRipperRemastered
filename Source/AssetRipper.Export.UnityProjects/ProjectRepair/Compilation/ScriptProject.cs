namespace AssetRipper.Export.UnityProjects.ProjectRepair.Compilation;

/// <summary>
/// What a project has for the compiler.
/// </summary>
/// <param name="UnityVersion">The version of the project.</param>
/// <param name="Assemblies">The assemblies with source.</param>
/// <param name="Libraries">The managed libraries below <c>Assets</c>, relative to the project.</param>
/// <param name="Modules">The built-in packages of the manifest, such as <c>com.unity.modules.physics</c>, with everything that they need.</param>
/// <param name="UsesNetFramework">Whether the project uses the class library of the .NET Framework instead of .NET Standard.</param>
/// <param name="Packages">The assemblies of the game that the project only has through a package of the manifest.</param>
internal sealed record ScriptProject(string UnityVersion, IReadOnlyList<ScriptAssembly> Assemblies, IReadOnlyList<string> Libraries, IReadOnlySet<string> Modules, bool UsesNetFramework, IReadOnlyList<string> Packages)
{
	/// <summary>
	/// What was left out and why, one sentence each, for the report.
	/// </summary>
	public IReadOnlyList<string> Notes { get; init; } = [];
}
