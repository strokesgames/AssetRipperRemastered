using AssetRipper.Export.UnityProjects.ProjectRepair.Compilation;
using AssetRipper.Export.UnityProjects.ProjectRepair.Repairs;
using ICSharpCode.Decompiler.TypeSystem;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Loop;

/// <summary>
/// Answers the questions of the repairs about the game and the project.
/// </summary>
/// <param name="compiler">Knows the project as it is now.</param>
/// <param name="files">The files of the project.</param>
/// <param name="libraries">The assemblies of the game.</param>
/// <param name="stubs">The methods without code.</param>
/// <param name="saved">What scenes and assets need.</param>
/// <param name="editorTypes">The types of the editor.</param>
internal sealed class RepairContext(IScriptCompiler compiler, ProjectFiles files, GameLibraries libraries, StubTokens stubs, SavedMembers saved, EditorTypes editorTypes) : IRepairContext
{
	private readonly MemberUsage usage = new(libraries);
	private readonly PlainConstructors plainConstructors = new(libraries, stubs);
	private readonly GameTypes gameTypes = new(libraries);

	/// <inheritdoc/>
	public ScriptProject Project => compiler.Project;

	/// <inheritdoc/>
	public ProjectFiles Files => files;

	/// <inheritdoc/>
	public ITypeDefinition? FindEditorType(FullTypeName name) => editorTypes.Find(name);

	/// <inheritdoc/>
	public string? FindLibrary(string namespaceOrType)
	{
		// Libraries below Assets are seen by all scripts, so only the ones with source can be missing.
		return gameTypes.FindAssembly(namespaceOrType, Project.Assemblies.Select(assembly => assembly.Name)) ?? editorTypes.FindHiddenLibrary(namespaceOrType);
	}

	/// <inheritdoc/>
	public bool HasCode(IMethod method)
	{
		string assembly = method.ParentModule?.AssemblyName ?? "";
		int token = MemberTokens.GetToken(method.MemberDefinition, assembly);
		return token != 0 && method.HasBody && !stubs.Get(assembly).Contains(token);
	}

	/// <inheritdoc/>
	public bool IsPlainConstructor(IMethod constructor) => plainConstructors.IsPlain(constructor);

	/// <inheritdoc/>
	public bool IsUsed(IEntity member) => usage.IsUsed(member);

	/// <inheritdoc/>
	public bool IsSavedByUnity(IField field) => saved.IsSaved(field);

	/// <inheritdoc/>
	public bool IsCalledByAssets(IMethod method) => saved.IsCalledByAssets(method);
}
