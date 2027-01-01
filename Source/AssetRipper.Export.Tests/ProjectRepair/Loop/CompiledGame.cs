using AssetRipper.Export.Tests.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.UnityProjects.ProjectRepair.Loop;
using ICSharpCode.Decompiler.Metadata;
using ICSharpCode.Decompiler.TypeSystem;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

namespace AssetRipper.Export.Tests.ProjectRepair.Loop;

/// <summary>
/// Some C# that was compiled to the assemblies of a game.
/// </summary>
internal sealed class CompiledGame : IDisposable
{
	private static readonly string RuntimeFolder = Path.GetDirectoryName(typeof(object).Assembly.Location)!;

	private readonly string folder;
	private readonly Dictionary<string, DecompilerTypeSystem> typeSystems = new(StringComparer.Ordinal);

	private CompiledGame(string folder)
	{
		this.folder = folder;
		Libraries = new GameLibraries(folder);
	}

	public GameLibraries Libraries { get; }

	/// <param name="sources">The names of the assemblies and their code. Each one can use the ones before it.</param>
	public static async Task<CompiledGame> Create(params (string Name, string Source)[] sources)
	{
		string folder = Path.Combine(Path.GetTempPath(), "AssetRipperTests", $"{nameof(CompiledGame)}_{Guid.NewGuid():N}");
		List<string> references = [Path.Combine(RuntimeFolder, "System.Runtime.dll"), Path.Combine(RuntimeFolder, "System.Collections.dll"), Path.Combine(RuntimeFolder, "System.Console.dll"), Path.Combine(RuntimeFolder, "System.Private.CoreLib.dll")];
		foreach ((string name, string source) in sources)
		{
			await Assert.That(await SourceCompiler.Compile(source, references, folder, name)).IsEmpty();
			references.Add(Path.Combine(folder, $"{name}.dll"));
		}
		return new CompiledGame(folder);
	}

	/// <summary>
	/// Finds a member as the decompiler has it.
	/// </summary>
	public IMember Find(string assembly, string type, string member, int parameters = -1)
	{
		if (!typeSystems.TryGetValue(assembly, out DecompilerTypeSystem? typeSystem))
		{
			string path = Path.Combine(folder, $"{assembly}.dll");
			UniversalAssemblyResolver resolver = new(path, false, null, streamOptions: PEStreamOptions.PrefetchEntireImage);
			resolver.AddSearchDirectory(RuntimeFolder);
			typeSystem = new DecompilerTypeSystem(Libraries.Find(assembly)!, resolver);
			typeSystems.Add(assembly, typeSystem);
		}
		return typeSystem.FindType(new FullTypeName(type)).GetDefinition()!.Members.First(m => m.Name == member && (parameters < 0 || ((IMethod)m).Parameters.Count == parameters));
	}

	/// <summary>
	/// The names of methods with these tokens.
	/// </summary>
	public IEnumerable<string> GetNames(string assembly, IEnumerable<int> tokens)
	{
		System.Reflection.Metadata.MetadataReader metadata = Libraries.Find(assembly)!.Metadata;
		return tokens.Select(token => metadata.GetString(metadata.GetMethodDefinition((System.Reflection.Metadata.MethodDefinitionHandle)MetadataTokens.EntityHandle(token)).Name));
	}

	public void Dispose()
	{
		Libraries.Dispose();
		Directory.Delete(folder, true);
	}
}
