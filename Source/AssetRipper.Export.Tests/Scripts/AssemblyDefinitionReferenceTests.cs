using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Assets.Bundles;
using AssetRipper.Assets.Collections;
using AssetRipper.Export.Configuration;
using AssetRipper.Export.UnityProjects;
using AssetRipper.Import.Platforms;
using AssetRipper.Import.Structure.Assembly.Managers;
using AssetRipper.IO.Files;
using AssetRipper.Primitives;
using AssetRipper.Processing;
using AssetRipper.SourceGenerated.Classes.ClassID_115;
using AssetRipper.SourceGenerated.Extensions;
using System.Text.Json;

namespace AssetRipper.Export.Tests.Scripts;

/// <summary>
/// Tests which assemblies the assembly definition of a decompiled assembly references.
/// </summary>
/// <remarks>
/// The game assemblies are built like Cpp2IL builds them: a type of another assembly is used directly,
/// so <see cref="ModuleDefinition.AssemblyReferences"/> does not list that assembly. The written module does,
/// unless only the argument of a custom attribute names the type.
/// </remarks>
internal class AssemblyDefinitionReferenceTests
{
	private const string LibraryAssembly = "Game.Library";
	private const string FeatureAssembly = "Game.Features";
	private const string UnusedAssembly = "Game.Unused";
	private static readonly UnityVersion Unity2021 = UnityVersion.Parse("2021.3.58f1");

	[Test]
	public async Task AssemblyThatOnlyTheWrittenModuleReferencesIsListed()
	{
		ExportResult result = Export(AddDerivedType);

		using (Assert.Multiple())
		{
			await Assert.That(result.MemoryReferences).DoesNotContain(LibraryAssembly).Because("otherwise this test does not cover an IL2CPP game");
			await Assert.That(result.References).IsEquivalentTo([LibraryAssembly]).Because("the engine and framework assemblies are not listed");
		}
	}

	[Test]
	public async Task AssemblyThatOnlyAnAttributeArgumentNamesIsListed()
	{
		ExportResult result = Export(AddTypeWithAttribute);

		using (Assert.Multiple())
		{
			await Assert.That(result.WrittenReferences).DoesNotContain(LibraryAssembly).Because("the written module stores the type as a string");
			await Assert.That(result.References).IsEquivalentTo([LibraryAssembly]);
			await Assert.That(result.Source).Contains("[Tracked(typeof(Widget))]").Because("this is why the source needs the assembly");
		}
	}

	[Test]
	public async Task ReferencesOfTheOriginalModuleAreKeptAndListedOnce()
	{
		ExportResult result = Export((module, widget) =>
		{
			AddDerivedType(module, widget);
			module.AssemblyReferences.Add(new AssemblyReference(UnusedAssembly, new Version(0, 0, 0, 0)));
			module.AssemblyReferences.Add(new AssemblyReference(LibraryAssembly, new Version(0, 0, 0, 0)));
		});

		await Assert.That(result.References).IsEquivalentTo([UnusedAssembly, LibraryAssembly]);
	}

	private static void AddDerivedType(ModuleDefinition module, TypeDefinition widget)
	{
		module.TopLevelTypes.Add(new TypeDefinition("Game", "Feature", TypeAttributes.Public | TypeAttributes.Class, widget));
	}

	private static void AddTypeWithAttribute(ModuleDefinition module, TypeDefinition widget)
	{
		CorLibTypeFactory types = module.CorLibTypeFactory;
		TypeReference baseType = new(module, types.CorLibScope, "System", "Attribute");
		TypeDefinition attribute = new("Game", "TrackedAttribute", TypeAttributes.Public | TypeAttributes.Class, baseType);
		module.TopLevelTypes.Add(attribute);
		TypeSignature systemType = new TypeReference(module, types.CorLibScope, "System", "Type").ToTypeSignature(false);
		MethodDefinition constructor = MethodDefinition.CreateConstructor(module, [systemType]);
		attribute.Methods.Add(constructor);

		TypeDefinition feature = new("Game", "Feature", TypeAttributes.Public | TypeAttributes.Class, types.Object.Type);
		CustomAttributeArgument argument = new(systemType, widget.ToTypeSignature(false));
		feature.CustomAttributes.Add(new CustomAttribute(constructor, new CustomAttributeSignature(argument)));
		module.TopLevelTypes.Add(feature);
	}

	/// <summary>
	/// Exports a game with two assemblies, one of which uses the class <c>Game.Widget</c> of the other.
	/// </summary>
	/// <param name="build">Fills the module of the assembly that uses the class with a class named <c>Game.Feature</c>.</param>
	private static ExportResult Export(Action<ModuleDefinition, TypeDefinition> build)
	{
		MonoManager manager = new((_) => { });
		manager.Initialize(new MixedGameStructure([], LocalFileSystem.Instance));

		ModuleDefinition library = AddModule(manager, LibraryAssembly);
		TypeDefinition widget = new("Game", "Widget", TypeAttributes.Public | TypeAttributes.Class, library.CorLibTypeFactory.Object.Type);
		library.TopLevelTypes.Add(widget);

		ModuleDefinition features = AddModule(manager, FeatureAssembly);
		build(features, widget);

		ProcessedAssetCollection collection = AssetCreator.CreateCollection(Unity2021);
		IMonoScript script = collection.CreateMonoScript();
		script.ClassName_R = "Feature";
		script.Namespace = "Game";
		script.AssemblyName = FeatureAssembly;

		FullConfiguration settings = new();
		settings.ExportSettings.ScriptExportMode = ScriptExportMode.Decompiled;
		GameData gameData = new((GameBundle)collection.Bundle, collection.Version, manager, null);
		ExportHandler handler = new(settings);
		handler.Process(gameData);
		VirtualFileSystem fileSystem = new();
		handler.Export(gameData, "/output", fileSystem);

		using JsonDocument document = JsonDocument.Parse(ReadFile($"/{FeatureAssembly}.asmdef"));
		string[] references = document.RootElement.GetProperty("references").EnumerateArray().Select(e => e.GetString()!).ToArray();
		Stream written = manager.GetStreamForAssembly(features.Assembly!);
		written.Position = 0;
		ModuleDefinition writtenModule = AssemblyDefinition.FromStream(written, createRuntimeContext: false).ManifestModule!;
		return new ExportResult(GetReferenceNames(features), GetReferenceNames(writtenModule), references, ReadFile("/Feature.cs"));

		string ReadFile(string ending)
		{
			return fileSystem.File.ReadAllText(fileSystem.Directory.EnumerateFiles("/output", "*", SearchOption.AllDirectories).Single(f => f.EndsWith(ending, StringComparison.Ordinal)));
		}
	}

	private static string[] GetReferenceNames(ModuleDefinition module)
	{
		return module.AssemblyReferences.Select(reference => reference.Name!.ToString()).ToArray();
	}

	private static ModuleDefinition AddModule(IAssemblyManager manager, string name)
	{
		AssemblyDefinition assembly = new(name, new Version(0, 0, 0, 0));
		ModuleDefinition module = new(name + ".dll", new AssemblyReference(manager.Mscorlib!));
		assembly.Modules.Add(module);
		manager.Add(assembly);
		return module;
	}

	/// <param name="MemoryReferences">The assemblies that the module in memory lists.</param>
	/// <param name="WrittenReferences">The assemblies that the written module references.</param>
	/// <param name="References">The references in the exported assembly definition.</param>
	/// <param name="Source">The decompiled source of <c>Game.Feature</c>.</param>
	private sealed record ExportResult(string[] MemoryReferences, string[] WrittenReferences, string[] References, string Source);
}
