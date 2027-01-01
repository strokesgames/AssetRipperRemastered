using AsmResolver.DotNet;
using AssetRipper.Assets.Bundles;
using AssetRipper.Assets.Collections;
using AssetRipper.Export.Configuration;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.UnityProjects;
using AssetRipper.Import.Structure.Assembly;
using AssetRipper.Import.Structure.Assembly.Managers;
using AssetRipper.IO.Files;
using AssetRipper.Primitives;
using AssetRipper.Processing;
using AssetRipper.SourceGenerated.Classes.ClassID_115;
using AssetRipper.SourceGenerated.Extensions;
using System.Text.Json;

namespace AssetRipper.Export.Tests.Scripts.SourceFixes;

/// <summary>
/// A game made of some C#, whose assemblies get the same faults as those of real games before they are exported as source.
/// </summary>
internal sealed class FaultyGame
{
	private readonly List<(string Name, byte[] Library)> assemblies = [];
	private readonly ScriptingBackend backend;
	private readonly Action<LoadedGame> damage;

	private FaultyGame(ScriptingBackend backend, Action<LoadedGame> damage)
	{
		this.backend = backend;
		this.damage = damage;
	}

	/// <summary>
	/// Compiles the assemblies of a game.
	/// </summary>
	/// <param name="damage">Changes the loaded assemblies like an obfuscator or the linker of Unity does.</param>
	/// <param name="sources">The names and the code of the assemblies. Each one can use those before it.</param>
	public static Task<FaultyGame> Create(Action<LoadedGame> damage, params (string Name, string Source)[] sources)
	{
		return Create(ScriptingBackend.IL2Cpp, damage, sources);
	}

	/// <summary>
	/// Compiles the assemblies of a game for a scripting backend.
	/// </summary>
	public static async Task<FaultyGame> Create(ScriptingBackend backend, Action<LoadedGame> damage, params (string Name, string Source)[] sources)
	{
		FaultyGame game = new(backend, damage);
		await UseFolder(async folder =>
		{
			List<string> references = [.. await WriteEngineReferences(folder)];
			foreach ((string name, string source) in sources)
			{
				List<string> errors = await SourceCompiler.Compile(source, references, folder, name);
				await Assert.That(errors).IsEmpty().Because("the code of the test itself has to be right");
				string path = Path.Combine(folder, $"{name}.dll");
				game.assemblies.Add((name, await File.ReadAllBytesAsync(path)));
				references.Add(path);
			}
		});
		return game;
	}

	/// <summary>
	/// Exports the game as source and compiles the result like Unity does, with the references of the assembly definitions.
	/// </summary>
	/// <param name="without">A processor that is left out, or null.</param>
	/// <param name="hiddenReference">An assembly, and one that its definition names but the compiler does not get.</param>
	/// <param name="withoutDefinition">An assembly whose definition is not used, or null.</param>
	public async Task<ExportedGame> Export(Type? without = null, (string Assembly, string Reference) hiddenReference = default, string? withoutDefinition = null)
	{
		LoadedGame game = Load();
		SampleHandler handler = new(game.Settings, without);
		handler.Process(game.Data);
		VirtualFileSystem files = new();
		handler.Export(game.Data, "/output", files);

		Dictionary<string, string> scripts = files.Directory.EnumerateFiles("/output/ExportedProject/Assets", "*.cs", SearchOption.AllDirectories)
			.ToDictionary(file => file, files.File.ReadAllText, StringComparer.Ordinal);
		Dictionary<string, string[]> references = files.Directory.EnumerateFiles("/output/ExportedProject/Assets", "*.asmdef", SearchOption.AllDirectories)
			.ToDictionary(file => Path.GetFileNameWithoutExtension(file), file => ReadReferences(files.File.ReadAllText(file)).Where(reference => assemblies.Any(a => a.Name == reference)).ToArray(), StringComparer.Ordinal);
		List<string> errors = [];
		await UseFolder(async folder =>
		{
			List<string> engine = await WriteEngineReferences(folder);
			foreach ((string name, _) in assemblies)
			{
				string[]? named = name == withoutDefinition ? null : references.GetValueOrDefault(name);
				List<string> sources = [];
				foreach ((string path, string text) in scripts.Where(script => script.Key.Contains($"/{name}/", StringComparison.Ordinal) && !script.Key.EndsWith("/AssemblyInfo.cs", StringComparison.Ordinal)))
				{
					if (named is null && path.Contains("/Editor/", StringComparison.OrdinalIgnoreCase))
					{
						// Without a definition, Unity compiles the scripts below such a folder into an assembly for the editor.
						continue;
					}
					sources.Add(Path.Combine(folder, $"{name}_{sources.Count}.cs"));
					await File.WriteAllTextAsync(sources[^1], text);
				}
				IEnumerable<string> used = named ?? assemblies.Select(a => a.Name).TakeWhile(n => n != name);
				used = used.Where(reference => (name, reference) != hiddenReference);
				List<string> found = await SourceCompiler.CompileFiles(sources, engine.Concat(used.Select(n => Path.Combine(folder, $"{n}.dll"))), folder, name);
				errors.AddRange(found);
				if (found.Count > 0)
				{
					// The assembly of the game takes the place of one that does not compile, so that the others can be compiled.
					await File.WriteAllBytesAsync(Path.Combine(folder, $"{name}.dll"), files.File.ReadAllBytes($"/output/AuxiliaryFiles/GameAssemblies/{name}.dll"));
				}
			}
		});
		string[] metadata = [.. files.Directory.EnumerateFiles("/output/ExportedProject/Assets", "*.cs.meta", SearchOption.AllDirectories)];
		return new ExportedGame(scripts, metadata, references, errors);
	}

	/// <summary>
	/// Loads the assemblies and damages them.
	/// </summary>
	public LoadedGame Load()
	{
		SampleManager manager = new(backend);
		manager.Load(typeof(UnityEngine.Object).Assembly.Location, LocalFileSystem.Instance);
		Dictionary<string, ModuleDefinition> modules = new(StringComparer.Ordinal);
		foreach ((string name, byte[] library) in assemblies)
		{
			// The manager keeps the stream, so it stays open.
			modules.Add(name, manager.Read(new MemoryStream(library), $"{name}.dll").ManifestModule!);
		}

		ProcessedAssetCollection collection = AssetCreator.CreateCollection(new UnityVersion(2022, 3, 62, UnityVersionType.Final, 3));
		IMonoScript script = collection.CreateMonoScript();
		script.ClassName_R = "Unused";
		script.AssemblyName = assemblies[^1].Name;
		FullConfiguration settings = new();
		settings.ExportSettings.ScriptExportMode = ScriptExportMode.Decompiled;
		LoadedGame game = new(modules, collection, settings, new GameData((GameBundle)collection.Bundle, collection.Version, manager, null));
		damage.Invoke(game);
		manager.ClearStreamCache();
		return game;
	}

	/// <summary>
	/// Writes the class library that <see cref="SampleManager"/> loads too, and returns it and the engine.
	/// </summary>
	private static async Task<List<string>> WriteEngineReferences(string folder)
	{
		string library = Path.Combine(folder, "System.Runtime.dll");
		await File.WriteAllBytesAsync(library, Basic.Reference.Assemblies.Net110.ReferenceInfos.SystemRuntime.ImageBytes);
		return [library, typeof(UnityEngine.Object).Assembly.Location];
	}

	private static string[] ReadReferences(string definition)
	{
		using JsonDocument document = JsonDocument.Parse(definition);
		return [.. document.RootElement.GetProperty("references").EnumerateArray().Select(e => e.GetString()!)];
	}

	private static async Task UseFolder(Func<string, Task> action)
	{
		string folder = Path.Combine(Path.GetTempPath(), "AssetRipperTests", $"FaultyGame_{Guid.NewGuid():N}");
		Directory.CreateDirectory(folder);
		try
		{
			await action.Invoke(folder);
		}
		finally
		{
			Directory.Delete(folder, true);
		}
	}

	private sealed class SampleHandler(FullConfiguration settings, Type? without) : ExportHandler(settings)
	{
		protected override IEnumerable<IAssetProcessor> GetProcessors()
		{
			return base.GetProcessors().Where(processor => processor.GetType() != without);
		}
	}

	private sealed class SampleManager : BaseManager
	{
		public SampleManager(ScriptingBackend backend) : base(_ => { })
		{
			ScriptingBackend = backend;
			AssemblyDefinition library = AssemblyDefinition.FromBytes(Basic.Reference.Assemblies.Net110.ReferenceInfos.SystemRuntime.ImageBytes, createRuntimeContext: false);
			library.Name = "mscorlib";
			library.ManifestModule!.Name = "mscorlib.dll";
			library.Version = new Version(4, 0, 0, 0);
			Add(library);
			new RuntimeContext(DotNetRuntimeInfo.NetCoreApp(10, 0), (bool?)null, library).AddAssembly(library);
		}

		public override ScriptingBackend ScriptingBackend { get; }
	}
}

/// <summary>
/// The loaded assemblies of a <see cref="FaultyGame"/>.
/// </summary>
/// <param name="Modules">The modules by the names of their assemblies.</param>
/// <param name="Collection">Takes further assets of the game.</param>
/// <param name="Settings">The settings of the export.</param>
/// <param name="Data">The game.</param>
internal sealed record LoadedGame(IReadOnlyDictionary<string, ModuleDefinition> Modules, ProcessedAssetCollection Collection, FullConfiguration Settings, GameData Data)
{
	/// <summary>
	/// The type with this full name.
	/// </summary>
	public TypeDefinition GetType(string fullName)
	{
		return Modules.Values.SelectMany(m => m.GetAllTypes()).Single(t => t.FullName == fullName);
	}

	/// <summary>
	/// Renames all methods with a name, and all references to them, like an obfuscator that gives equal names equal new names.
	/// </summary>
	public void RenameMethods(string oldName, string newName)
	{
		foreach (ModuleDefinition module in Modules.Values)
		{
			foreach (MemberReference reference in module.GetImportedMemberReferences().Where(r => r.Name == oldName).ToList())
			{
				reference.Name = newName;
			}
			foreach (MethodDefinition method in module.GetAllTypes().SelectMany(t => t.Methods).Where(m => m.Name == oldName).ToList())
			{
				method.Name = newName;
			}
		}
	}
}

/// <summary>
/// An export of a <see cref="FaultyGame"/>.
/// </summary>
/// <param name="Scripts">The texts of the scripts by their paths.</param>
/// <param name="Metadata">The paths of the metadata files of the scripts.</param>
/// <param name="References">The assemblies of the game in the references of the assembly definitions, by the names of the assemblies.</param>
/// <param name="Errors">What the compiler said, without positions.</param>
internal sealed record ExportedGame(IReadOnlyDictionary<string, string> Scripts, IReadOnlyList<string> Metadata, IReadOnlyDictionary<string, string[]> References, IReadOnlyList<string> Errors)
{
	/// <summary>
	/// The codes of the errors, for example <c>CS0535</c>.
	/// </summary>
	public IEnumerable<string> ErrorCodes => Errors.Select(error => error["error ".Length..error.IndexOf(':')]).Distinct();

	/// <summary>
	/// The paths and the texts of all scripts.
	/// </summary>
	public string AllText => string.Join('\n', Scripts.OrderBy(script => script.Key, StringComparer.Ordinal).Select(script => $"{script.Key}\n{script.Value}"));

	/// <summary>
	/// The text of the script with this file name.
	/// </summary>
	public string GetScript(string name)
	{
		return Scripts.Single(script => script.Key.EndsWith($"/{name}.cs", StringComparison.Ordinal)).Value;
	}
}
