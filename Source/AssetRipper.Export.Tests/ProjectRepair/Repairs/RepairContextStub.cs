using AssetRipper.Export.Scripts;
using AssetRipper.Export.UnityProjects.ProjectRepair;
using AssetRipper.Export.UnityProjects.ProjectRepair.Compilation;
using AssetRipper.Export.UnityProjects.ProjectRepair.Repairs;
using ICSharpCode.Decompiler.TypeSystem;

namespace AssetRipper.Export.Tests.ProjectRepair.Repairs;

/// <summary>
/// Answers the questions of the repairs from lists that a test fills.
/// </summary>
internal sealed class RepairContextStub : IRepairContext
{
	private readonly Lazy<DecompilerTypeSystem[]> editor;

	/// <param name="files">The project.</param>
	/// <param name="assemblies">The assemblies with source. They have no definitions.</param>
	/// <param name="editorLibraries">The libraries of the editor.</param>
	public RepairContextStub(ProjectFiles files, IEnumerable<string> assemblies, Dictionary<string, byte[]> editorLibraries)
	{
		Files = files;
		Project = new ScriptProject("2022.3.62f3", [.. assemblies.Select(name => new ScriptAssembly(name, null, [], [], [], true))], [], new HashSet<string>(), false, []);
		editor = new(() =>
		{
			ILSpyAssemblyResolver resolver = new(RepairFixture.CreateManager(editorLibraries, null));
			return [.. editorLibraries.Keys.Prepend(typeof(object).Assembly.GetName().Name!).Select(name => new DecompilerTypeSystem(resolver.Resolve(new Name(name))!, resolver))];
		});
	}

	public ScriptProject Project { get; set; }

	public ProjectFiles Files { get; }

	/// <summary>
	/// The libraries by the namespaces and types that they have.
	/// </summary>
	public Dictionary<string, string> Libraries { get; } = new(StringComparer.Ordinal);

	/// <summary>
	/// The names of the types whose constructors only store values.
	/// </summary>
	public HashSet<string> PlainTypes { get; } = new(StringComparer.Ordinal);

	/// <summary>
	/// The full names of the methods without code. A constructor has the name of its type.
	/// </summary>
	public HashSet<string> Stubs { get; } = new(StringComparer.Ordinal);

	/// <summary>
	/// The full names of the members that other code uses.
	/// </summary>
	public HashSet<string> Used { get; } = new(StringComparer.Ordinal);

	/// <summary>
	/// The full names of the fields that Unity saves.
	/// </summary>
	public HashSet<string> Saved { get; } = new(StringComparer.Ordinal);

	/// <summary>
	/// The full names of the methods that assets call.
	/// </summary>
	public HashSet<string> CalledByAssets { get; } = new(StringComparer.Ordinal);

	public ITypeDefinition? FindEditorType(FullTypeName name)
	{
		return editor.Value.Select(system => system.MainModule.GetTypeDefinition(name)).FirstOrDefault(type => type is not null);
	}

	public string? FindLibrary(string namespaceOrType)
	{
		return Libraries.GetValueOrDefault(namespaceOrType);
	}

	public bool HasCode(IMethod method)
	{
		return !Stubs.Contains(method.IsConstructor ? method.DeclaringType.FullName : method.FullName);
	}

	public bool IsPlainConstructor(IMethod constructor)
	{
		return PlainTypes.Contains(constructor.DeclaringType.FullName);
	}

	public bool IsUsed(IEntity member)
	{
		return Used.Contains(member.FullName);
	}

	public bool IsSavedByUnity(IField field)
	{
		return Saved.Contains(field.FullName);
	}

	public bool IsCalledByAssets(IMethod method)
	{
		return CalledByAssets.Contains(method.FullName);
	}

	private sealed class Name(string name) : ICSharpCode.Decompiler.Metadata.IAssemblyReference
	{
		string ICSharpCode.Decompiler.Metadata.IAssemblyReference.Name => name;
		public string FullName => name;
		public Version? Version => null;
		public string? Culture => null;
		public byte[]? PublicKeyToken => null;
		public bool IsWindowsRuntime => false;
		public bool IsRetargetable => false;
	}
}
