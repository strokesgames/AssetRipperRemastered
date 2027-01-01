using AssetRipper.Export.UnityProjects.ProjectRepair.Compilation;
using ICSharpCode.Decompiler.TypeSystem;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Repairs;

/// <summary>
/// What a repair can ask about the game and the project.
/// </summary>
internal interface IRepairContext
{
	/// <summary>
	/// The project.
	/// </summary>
	ScriptProject Project { get; }

	/// <summary>
	/// The files of the project, for the ones that are no scripts: assembly definitions, <c>csc.rsp</c> and the manifest.
	/// </summary>
	ProjectFiles Files { get; }

	/// <summary>
	/// Finds a type in the libraries of the editor. It has the members that the linker removed from the game.
	/// </summary>
	ITypeDefinition? FindEditorType(FullTypeName name);

	/// <summary>
	/// Finds a library of the framework or the game that has a namespace or type and that the assembly does not see.
	/// </summary>
	/// <returns>The name of the library, or null.</returns>
	string? FindLibrary(string namespaceOrType);

	/// <summary>
	/// Whether there was code for the method before the repair. The export writes a stub for a method without code.
	/// </summary>
	bool HasCode(IMethod method);

	/// <summary>
	/// Whether a constructor only stores values and calls constructors that do the same, so that a call of it can do no harm.
	/// </summary>
	bool IsPlainConstructor(IMethod constructor);

	/// <summary>
	/// Whether other code of the game uses a member.
	/// </summary>
	bool IsUsed(IEntity member);

	/// <summary>
	/// Whether Unity saves a field in scenes and assets.
	/// </summary>
	bool IsSavedByUnity(IField field);

	/// <summary>
	/// Whether an event in a scene or asset, or an animation, calls a method by its name.
	/// </summary>
	bool IsCalledByAssets(IMethod method);
}
