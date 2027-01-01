using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Export.Configuration;
using AssetRipper.Export.Tests.Unity7;
using AssetRipper.Export.UnityProjects.Scripts;
using AssetRipper.Import.Configuration;
using AssetRipper.Import.Skipping;
using AssetRipper.Import.Structure;
using AssetRipper.Import.Structure.Assembly;
using AssetRipper.Import.Structure.Assembly.Managers;
using AssetRipper.IO.Files;
using AssetRipper.Primitives;

namespace AssetRipper.Export.Tests.Scripts;

/// <summary>
/// The assemblies that the editor provides and that the reference assembly table does not have, because it ends with a beta of Unity 6000.2.
/// </summary>
internal class EditorProvidedAssembliesTests
{
	private const string ListPath = $"{CoreClrTestPlayer.DataFolder}/{PlayerAssemblyList.FileName}";

	private static readonly UnityVersion Unity6000_5 = UnityVersion.Parse("6000.5.3f1");

	/// <summary>
	/// The assemblies of the test player besides mscorlib and what each one refers to.
	/// </summary>
	private static readonly (string Name, string? Reference)[] Assemblies =
	[
		("UnityEngine.CoreModule", "Unity.Scripting"),
		("Unity.Scripting", "System.Collections.Immutable"),
		("System.Collections.Immutable", null),
		("System.Text.Json", null),
		("Mod", null),
		("Game", "System.Text.Json"),
	];

	[Test]
	[Arguments("6000.2.6f2")]
	[Arguments("6000.3.1f1")]
	[Arguments("6000.5.3f1")]
	public async Task AssembliesThatDidNotComeFromTheProjectAreNotExported(string version)
	{
		string[] provided = GetProvided(UnityVersion.Parse(version), """{"names":["UnityEngine.CoreModule.dll","Unity.Scripting.dll","Game.dll"],"types":[2,2,16]}""");

		await Assert.That(provided).IsEquivalentTo(["UnityEngine.CoreModule", "Unity.Scripting", "System.Collections.Immutable", "System.Text.Json"])
			.Because("the list only leaves out the class library, and mods that were added later");
	}

	[Test]
	public async Task PluginNamedLikeTheClassLibraryIsExported()
	{
		string[] provided = GetProvided(Unity6000_5, """{"names":["UnityEngine.CoreModule.dll","Unity.Scripting.dll","Game.dll","System.Text.Json.dll","System.Collections.Immutable.dll"],"types":[2,2,16,16,16]}""");

		await Assert.That(provided).IsEquivalentTo(["UnityEngine.CoreModule", "Unity.Scripting"]).Because("the project has these two libraries as plugins");
	}

	[Test]
	[Arguments(null)]
	[Arguments("not json")]
	[Arguments("""{"names":["UnityEngine.CoreModule.dll"],"types":[]}""")]
	public async Task WithoutAReadableListTheEngineDecides(string? list)
	{
		string[] provided = GetProvided(Unity6000_5, list);

		await Assert.That(provided).IsEquivalentTo(["UnityEngine.CoreModule", "Unity.Scripting", "System.Collections.Immutable"])
			.Because("the engine needs these, but only the game needs System.Text.Json");
	}

	[Test]
	[Arguments(null, "")]
	[Arguments("""{"names":["UnityEngine.CoreModule.dll"],"types":[2]}""", "")]
	[Arguments("""{"names":["UnityEngine.CoreModule.dll"],"types":[]}""", "File 'ScriptingAssemblies.json' could not be read: It has 1 names but 0 types. "
		+ "Libraries that the Unity editor has itself may be exported as part of the project.")]
	public async Task ListThatIsNotReadableIsReported(string? list, string report)
	{
		using GameStructure structure = Load(list);

		using (Assert.Multiple())
		{
			await Assert.That(string.Join('|', SkipReport.ForLoading(structure.FileCollection).GetItems().Select(item => item.ToString()))).IsEqualTo(report);
			await Assert.That(structure.AssemblyManager.GetAssemblies().Count()).IsEqualTo(Assemblies.Length + 1).Because("the scripts do not depend on the list");
		}
	}

	/// <summary>
	/// The references of an assembly are only read while the export is prepared, where nothing else would catch the failure.
	/// </summary>
	[Test]
	public async Task EngineAssemblyWithDamagedReferencesDoesNotEndTheExport()
	{
		ModuleDefinition damaged = CreateModule("UnityEngine.CoreModule", null);
		damaged.AssemblyReferences.Add(new DamagedReference());
		BaseManager manager = new MonoManager(_ => { });
		foreach (ModuleDefinition module in (ModuleDefinition[])[damaged, CreateModule("UnityEngine.UIModule", "Unity.Scripting"), CreateModule("Unity.Scripting", null), CreateModule("Game", null)])
		{
			manager.Add(module.Assembly!);
		}

		Dictionary<string, UnityGuid> references = ReferenceAssemblies.GetReferenceAssemblies(manager, Unity6000_5);
		ReferenceAssemblies.GetReferenceAssemblies(manager, Unity6000_5);

		using (Assert.Multiple())
		{
			await Assert.That(references.Keys).Contains("Unity.Scripting").Because("the other module needs it");
			await Assert.That(references.Keys).DoesNotContain("Game");
			await Assert.That(string.Join('|', manager.Skipped.GetItems().Select(item => item.ToString()))).IsEqualTo("Assembly 'UnityEngine.CoreModule' does not say which assemblies it needs: "
				+ "Simulated failure. Those that only this one needs may be exported, although the Unity editor has them itself.").Because("an export asks twice, but it is one problem");
		}
	}

	[Test]
	[Arguments("6000.0.79f1")]
	[Arguments("6000.2.0b6")]
	public async Task VersionsOfTheTableOnlyUseTheTable(string version)
	{
		string list = """{"names":["UnityEngine.CoreModule.dll","Unity.Scripting.dll","Game.dll"],"types":[2,2,16]}""";

		await Assert.That(GetProvided(UnityVersion.Parse(version), list)).IsEquivalentTo(["UnityEngine.CoreModule"]).Because("the table has this module");
	}

	[Test]
	public async Task DecompiledScriptsHaveNoAssemblyOfTheEditor()
	{
		using GameStructure structure = Load("""{"names":["UnityEngine.CoreModule.dll","Unity.Scripting.dll","Game.dll"],"types":[2,2,16]}""");
		FullConfiguration settings = new();
		settings.ExportSettings.ScriptExportMode = ScriptExportMode.Decompiled;
		settings.SetProjectSettings(Unity6000_5);
		ScriptExporter exporter = new(structure.AssemblyManager, settings);

		using (Assert.Multiple())
		{
			await Assert.That(exporter.GetExportType("Unity.Scripting")).IsEqualTo(AssemblyExportType.Skip);
			await Assert.That(exporter.GetExportType("System.Collections.Immutable")).IsEqualTo(AssemblyExportType.Skip);
			await Assert.That(exporter.GetExportType("Game")).IsEqualTo(AssemblyExportType.Decompile);
			await Assert.That(exporter.GetExportType("Mod")).IsEqualTo(AssemblyExportType.Decompile);
		}
	}

	private static string[] GetProvided(UnityVersion version, string? list)
	{
		using GameStructure structure = Load(list);
		Dictionary<string, UnityGuid> references = ReferenceAssemblies.GetReferenceAssemblies(structure.AssemblyManager, version);
		return Assemblies.Select(a => a.Name).Where(references.ContainsKey).ToArray();
	}

	private static GameStructure Load(string? list)
	{
		VirtualFileSystem fileSystem = CoreClrTestPlayer.CreateWindowsPlayer();
		fileSystem.Directory.Create(CoreClrTestPlayer.DataManagedFolder);
		CoreClrTestPlayer.WriteFile(fileSystem, $"{CoreClrTestPlayer.DataManagedFolder}/mscorlib.dll", CoreClrTestPlayer.Mscorlib());
		foreach ((string name, string? reference) in Assemblies)
		{
			CoreClrTestPlayer.WriteFile(fileSystem, $"{CoreClrTestPlayer.DataManagedFolder}/{name}.dll", CreateAssembly(name, reference));
		}
		if (list is not null)
		{
			CoreClrTestPlayer.WriteFile(fileSystem, ListPath, System.Text.Encoding.UTF8.GetBytes(list));
		}
		return GameStructure.Load([CoreClrTestPlayer.Root], fileSystem, new CoreConfiguration());
	}

	/// <summary>
	/// An assembly whose only type derives from a type of another assembly.
	/// </summary>
	private static byte[] CreateAssembly(string name, string? reference)
	{
		using MemoryStream stream = new();
		CreateModule(name, reference).Write(stream);
		return stream.ToArray();
	}

	private static ModuleDefinition CreateModule(string name, string? reference)
	{
		AssemblyDefinition assembly = new(name, new Version(0, 0, 0, 0));
		ModuleDefinition module = new($"{name}.dll", new AssemblyReference("mscorlib", new Version(4, 0, 0, 0)));
		assembly.Modules.Add(module);
		if (reference is not null)
		{
			AssemblyReference target = new(reference, new Version(0, 0, 0, 0));
			module.AssemblyReferences.Add(target);
			module.TopLevelTypes.Add(new TypeDefinition(name, "Thing", TypeAttributes.Public | TypeAttributes.Class, new TypeReference(module, target, reference, "Thing")));
		}
		return module;
	}

	/// <summary>
	/// A reference whose name cannot be read. Like in a file, that only shows when somebody asks for the name.
	/// </summary>
	private sealed class DamagedReference : AssemblyReference
	{
		public DamagedReference() : base(new MetadataToken(TableIndex.AssemblyRef, 0))
		{
		}

		protected override AsmResolver.Utf8String? GetName() => throw new BadImageFormatException("Simulated failure.");
	}
}
