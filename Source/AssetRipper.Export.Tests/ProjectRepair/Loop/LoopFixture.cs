using AssetRipper.Export.UnityProjects;
using AssetRipper.Export.UnityProjects.ProjectRepair;
using AssetRipper.Export.UnityProjects.ProjectRepair.Compilation;
using AssetRipper.Export.UnityProjects.ProjectRepair.Loop;
using AssetRipper.Export.UnityProjects.ProjectRepair.Repairs;
using AssetRipper.Export.UnityProjects.ProjectRepair.Sources;
using AssetRipper.Export.UnityProjects.Scripts;
using ICSharpCode.Decompiler;
using ICSharpCode.Decompiler.TypeSystem;

namespace AssetRipper.Export.Tests.ProjectRepair.Loop;

/// <summary>
/// The loop alone on a project with several assemblies, which all have the same two scripts.
/// </summary>
internal sealed class LoopFixture : IDisposable
{
	private readonly ExportedGame game;

	private LoopFixture(ExportedGame game, ProjectFiles files, RepairLoop loop)
	{
		this.game = game;
		Files = files;
		Loop = loop;
	}

	public ProjectFiles Files { get; }

	public RepairLoop Loop { get; }

	/// <summary>
	/// The path of a script in an assembly.
	/// </summary>
	public static string GetPath(string assembly, string script) => $"Assets/Scripts/{assembly}/Game/{script}";

	/// <param name="compiler">The compiler, with the references between the assemblies.</param>
	/// <param name="repairs">The repairs.</param>
	/// <param name="assemblies">The names of the assemblies.</param>
	public static async Task<LoopFixture> Create(FakeCompiler compiler, IReadOnlyList<IScriptRepair> repairs, params string[] assemblies)
	{
		ExportedGame game = await ExportedGame.Create();
		string scripts = Path.Combine(game.ProjectPath, "Assets", "Scripts");
		foreach (string assembly in assemblies)
		{
			Directory.CreateDirectory(Path.Combine(scripts, assembly, "Game"));
			foreach (string script in (string[])["Door.cs", "Gate.cs"])
			{
				File.Copy(Path.Combine(scripts, "Assembly-CSharp", "Game", script), Path.Combine(scripts, assembly, "Game", script));
			}
		}
		Directory.Delete(Path.Combine(scripts, "Assembly-CSharp"), true);

		ProjectFiles files = new(game.ProjectPath, Path.Combine(game.RepairFolder, "Work"));
		compiler.Open(files, "");
		ScriptDecompiler decompiler = ExportHandler.CreateScriptExporter(game.Loaded.Data, game.Loaded.Settings).Decompiler;
		ScriptSources sources = new((assembly, file, path) =>
		{
			OpenedScript? script = decompiler.OpenFile(game.Loaded.Data.AssemblyManager.GetAssemblies().First(a => a.Name == "Assembly-CSharp"), file, path);
			if (script is not null)
			{
				script = new OpenedScript(assembly, path, script.Tree, new DecompilerSettings().CSharpFormattingOptions);
				script.Print();
			}
			return script;
		}, files);
		return new LoopFixture(game, files, new RepairLoop(compiler, repairs, new Context(compiler, files), sources, files));
	}

	/// <summary>
	/// The names of the repairs in effect with their assemblies, in the order in which they were made.
	/// </summary>
	public string Changes => string.Join(' ', Loop.Changes.Select(change => $"{change.Assembly}:{change.Repair}"));

	public string Read(string assembly, string script) => Files.ReadText(GetPath(assembly, script));

	public void Dispose() => game.Dispose();

	private sealed class Context(IScriptCompiler compiler, ProjectFiles files) : IRepairContext
	{
		public ScriptProject Project => compiler.Project;
		public ProjectFiles Files => files;
		public ITypeDefinition? FindEditorType(FullTypeName name) => null;
		public string? FindLibrary(string namespaceOrType) => null;
		public bool HasCode(IMethod method) => true;
		public bool IsPlainConstructor(IMethod constructor) => false;
		public bool IsUsed(IEntity member) => true;
		public bool IsSavedByUnity(IField field) => true;
		public bool IsCalledByAssets(IMethod method) => true;
	}
}
