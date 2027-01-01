using AsmResolver.DotNet;
using AssetRipper.Assets;
using AssetRipper.Assets.Bundles;
using AssetRipper.Assets.Collections;
using AssetRipper.Export.Configuration;
using AssetRipper.Export.PrimaryContent;
using AssetRipper.Export.Tests.ExportFailures;
using AssetRipper.Export.Tests.Unity7;
using AssetRipper.Export.UnityProjects;
using AssetRipper.Export.UnityProjects.Project;
using AssetRipper.Export.UnityProjects.Scripts;
using AssetRipper.Import.AssetCreation;
using AssetRipper.Import.Skipping;
using AssetRipper.Import.Structure.Assembly.Managers;
using AssetRipper.IO.Files;
using AssetRipper.IO.Files.SerializedFiles;
using AssetRipper.Primitives;
using AssetRipper.Processing;
using AssetRipper.Processing.Prefabs;
using AssetRipper.SourceGenerated.Classes.ClassID_1;
using AssetRipper.SourceGenerated.Classes.ClassID_320;
using AssetRipper.SourceGenerated.Classes.ClassID_49;
using AssetRipper.SourceGenerated.Classes.ClassID_78;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.Yaml;

namespace AssetRipper.Export.Tests.Skipping;

/// <summary>
/// One asset, file or step that cannot be exported does not end the export.
/// </summary>
internal class ExportTests
{
	private const string AssetsPath = "/output/ExportedProject/Assets/TextAsset";

	/// <summary>
	/// The exception is thrown before the first asset is exported, while the export is prepared.
	/// </summary>
	[Test]
	public async Task AssetWithoutACollectionIsSkippedInAProjectExport()
	{
		GameData gameData = CreateGame(["Text0", "Broken", "Text2"]);
		VirtualFileSystem fileSystem = new();

		new ScriptedExportHandler(CreateCollection).Export(gameData, "output", fileSystem);

		using (Assert.Multiple())
		{
			await Assert.That(ListTextAssets(fileSystem)).IsEqualTo("Text0 Text2");
			await Assert.That(GetSkipped(gameData)).IsEqualTo("TextAsset 'Broken' (path ID 2) in 'game' could not be prepared for the export: Simulated failure."
				+ " It is not exported, together with the assets that would be in the same file, and references to them are missing.");
		}
	}

	[Test]
	public async Task AssetWithoutACollectionIsSkippedInAPrimaryContentExport()
	{
		GameData gameData = CreateGame(["Text0", "Broken", "Text2"]);
		FullConfiguration settings = new();
		settings.ExportRootPath = "/output";
		VirtualFileSystem fileSystem = new();
		PrimaryContentExporter exporter = PrimaryContentExporter.CreateDefault(gameData, settings);
		exporter.RegisterHandler<ITextAsset>(new ThrowingExtractor());

		exporter.Export(gameData.GameBundle, settings, fileSystem);

		using (Assert.Multiple())
		{
			await Assert.That(string.Join(' ', fileSystem.Directory.GetFiles("/output", "*", SearchOption.AllDirectories).Select(path => Path.GetFileNameWithoutExtension(path)).Order(StringComparer.Ordinal))).IsEqualTo("Text0 Text2");
			await Assert.That(GetSkipped(gameData)).StartsWith("TextAsset 'Broken' (path ID 2)");
		}
	}

	/// <summary>
	/// The parts of one asset would all fail for the same reason, so only the first one is tried.
	/// </summary>
	[Test]
	public async Task GroupOfAssetsWithoutACollectionIsReportedOnce()
	{
		GameData gameData = CreateGame(["Broken 1", "Broken 2", "Text"]);
		ITextAsset[] assets = gameData.GameBundle.FetchAssets().OfType<ITextAsset>().ToArray();
		assets[0].MainAsset = assets[0];
		assets[1].MainAsset = assets[0];

		new ScriptedExportHandler(CreateCollection).Export(gameData, "output", new VirtualFileSystem());

		await Assert.That(SkipReport.ForExport(gameData.GameBundle).Count).IsEqualTo(1);
	}

	/// <summary>
	/// Two collections contain the shared asset. This used to end the export with "An item with the same key has already been added".
	/// </summary>
	[Test]
	[Arguments(false)]
	[Arguments(true)]
	public async Task AssetInTwoCollectionsHasTheSameOwnerInEveryOrder(bool reversed)
	{
		VirtualFileSystem fileSystem = SyntheticGame.CreatePlayer();
		SyntheticGame.AddFile(fileSystem, "level0", SyntheticGame.CreateTextFile(["Shared", "First", "Second"]));
		using Import.Structure.GameStructure structure = Import.Structure.GameStructure.Load([Unity7.CoreClrTestPlayer.Root], fileSystem, new FullConfiguration());
		Dictionary<string, ITextAsset> assets = structure.FileCollection.FetchAssets().OfType<ITextAsset>().Where(asset => !asset.Name.IsEmpty).ToDictionary(asset => asset.Name.String);
		PairCollection first = new(assets["First"], assets["Shared"]);
		PairCollection second = new(assets["Second"], assets["Shared"]);
		FullConfiguration settings = new();
		ProjectExporter exporter = new(settings, structure.AssemblyManager);

		ProjectAssetContainer container = new(exporter, settings, [], reversed ? [second, first] : [first, second]);

		container.CurrentCollection = second;
		using (Assert.Multiple())
		{
			await Assert.That(container.CreateExportPointer(assets["Shared"]).GUID).IsEqualTo(first.GUID);
			await Assert.That(SkipReport.ForExport(structure.FileCollection).GetItems().Single().ToString()).Contains("is part of two exported files");
		}
	}

	/// <summary>
	/// Each collection lists the shared assets in another order, so the one that is met first depends on the order of the collections.
	/// </summary>
	[Test]
	[Arguments(false)]
	[Arguments(true)]
	public async Task SeveralAssetsInTwoCollectionsHaveTheSameOwnerInEveryOrder(bool reversed)
	{
		VirtualFileSystem fileSystem = SyntheticGame.CreatePlayer();
		SyntheticGame.AddFile(fileSystem, "level0", SyntheticGame.CreateTextFile(["Shared 1", "Other", "Shared 2", "Own"]));
		using Import.Structure.GameStructure structure = Import.Structure.GameStructure.Load([Unity7.CoreClrTestPlayer.Root], fileSystem, new FullConfiguration());
		Dictionary<string, ITextAsset> assets = structure.FileCollection.FetchAssets().OfType<ITextAsset>().Where(asset => !asset.Name.IsEmpty).ToDictionary(asset => asset.Name.String);
		PairCollection first = new(assets["Shared 1"], assets["Shared 2"]);
		PairCollection second = new(assets["Shared 2"], assets["Shared 1"], assets["Other"]);
		PairCollection current = new(assets["Own"]);
		FullConfiguration settings = new();
		ProjectExporter exporter = new(settings, structure.AssemblyManager);

		ProjectAssetContainer container = new(exporter, settings, [], reversed ? [second, first, current] : [first, second, current]);

		container.CurrentCollection = current;
		using (Assert.Multiple())
		{
			await Assert.That(container.CreateExportPointer(assets["Shared 1"]).GUID).IsEqualTo(first.GUID);
			await Assert.That(container.CreateExportPointer(assets["Shared 2"]).GUID).IsEqualTo(first.GUID);
			await Assert.That(SkipReport.ForExport(structure.FileCollection).Count).IsEqualTo(1).Because("the two files are named once");
		}
	}

	[Test]
	public async Task PostExporterThatThrowsDoesNotKeepTheNextOneFromRunning()
	{
		GameData gameData = CreateGame(["Text"]);
		VirtualFileSystem fileSystem = new();
		using ExportControl control = new();

		new ScriptedExportHandler(null, new ScriptedPostExporter(_ => throw new InvalidOperationException("Simulated failure.")), new ScriptedPostExporter(files => files.File.WriteAllText("/last", "")))
			.Export(gameData, "output", fileSystem, control);

		using (Assert.Multiple())
		{
			await Assert.That(fileSystem.File.Exists("/last")).IsTrue();
			await Assert.That(control.Skipped!.Count).IsEqualTo(1);
		}
	}

	/// <summary>
	/// The first half of the damaged file can be read.
	/// </summary>
	[Test]
	public async Task StreamingAssetThatCannotBeReadIsLeftOutCompletely()
	{
		GameData gameData = CreateGame(["Text"]);
		VirtualFileSystem files = new();
		files.Directory.Create("/game");
		CoreClrTestPlayer.WriteFile(files, "/game/damaged", new byte[300_000]);
		CoreClrTestPlayer.WriteFile(files, "/game/intact", [1, 2, 3]);
		FailingFileSystem source = new(files, openRead: (path, stream) => path.EndsWith("damaged", StringComparison.Ordinal) ? new CutOffStream(150_000) : stream);
		VirtualFileSystem target = new();

		ExportSteps.CopyStreamingAsset(gameData, source, "/game/damaged", target, "/damaged");
		ExportSteps.CopyStreamingAsset(gameData, source, "/game/intact", target, "/intact");

		using (Assert.Multiple())
		{
			await Assert.That(target.File.Exists("/damaged")).IsFalse();
			await Assert.That(target.File.ReadAllBytes("/intact")).IsEquivalentTo(new byte[] { 1, 2, 3 });
			await Assert.That(GetSkipped(gameData)).IsEqualTo("/game/damaged could not be copied: Simulated damage. The file is missing in the export.");
		}
	}

	[Test]
	public async Task ScriptsAreExportedWithoutARecoveryThatCannotBePrepared()
	{
		GameData gameData = CreateGame(["Text"]);

		ExportSteps.PrepareScriptRecovery(gameData, () => throw new InvalidOperationException("Simulated failure."));

		await Assert.That(GetSkipped(gameData)).IsEqualTo("Script recovery could not be prepared: Simulated failure. The scripts are exported without the script recovery features.");
	}

	/// <summary>
	/// Writing the first component stops in the middle of its document, which must not leave anything in the next one.
	/// </summary>
	[Test]
	public async Task DocumentAfterAComponentThatCannotBeWrittenIsComplete()
	{
		BrokenAssets assets = new();
		assets.AddPrefabWithBrokenComponent("Prefab");
		GameData gameData = assets.CreateGameData();
		IPlayableDirector broken = gameData.GameBundle.FetchAssets().OfType<IPlayableDirector>().Single();
		IGameObject next = broken.GameObject_C8P!;
		FullConfiguration settings = new();
		ProjectExporter exporter = new(settings, gameData.AssemblyManager);
		PrefabExportCollection collection = new(new SceneYamlExporter(), gameData.GameBundle.FetchAssets().OfType<PrefabHierarchyObject>().Single());
		ManagerExportCollection tags = new(new ManagerAssetExporter(), gameData.GameBundle.FetchAssets().OfType<ITagManager>().Single());
		ProjectAssetContainer container = new(exporter, settings, [], [collection, tags]);
		container.CurrentCollection = collection;
		DocumentFactory documents = new(container, true);

		YamlDocument? brokenDocument = documents.TryCreate(broken);
		YamlDocument? nextDocument = documents.TryCreate(next);

		using (Assert.Multiple())
		{
			await Assert.That(brokenDocument).IsNull();
			await Assert.That(Write(nextDocument!)).IsEqualTo(Write(new DocumentFactory(container, true).TryCreate(next)!));
			await Assert.That(GetSkipped(gameData)).StartsWith("PlayableDirector").And.Contains("could not be written");
		}

		static string Write(YamlDocument document)
		{
			using StringWriter text = new();
			YamlWriter writer = new();
			writer.WriteHead(text);
			writer.WriteDocument(document);
			writer.WriteTail(text);
			return text.ToString();
		}
	}

	[Test]
	public async Task CancellingInAPostExporterStillEndsTheExport()
	{
		ScriptedExportHandler handler = new(null, new ScriptedPostExporter(_ => throw new OperationCanceledException()));

		await Assert.That(() => handler.Export(CreateGame(["Text"]), "output", new VirtualFileSystem())).Throws<OperationCanceledException>();
	}

	/// <summary>
	/// The other assembly is still saved, and no empty file is left behind.
	/// </summary>
	[Test]
	public async Task DamagedAssemblyDoesNotKeepTheOthersFromBeingSaved()
	{
		BaseManager manager = new UnwritableAssemblyManager("Damaged");
		manager.Add(CreateAssembly("Damaged"));
		manager.Add(CreateAssembly("Intact"));
		manager.Add(CreateAssembly(null));
		GameData gameData = CreateGame(["Text"]) with { AssemblyManager = manager };
		VirtualFileSystem fileSystem = new();
		FullConfiguration settings = new();
		settings.ExportRootPath = "/output";

		new DllPostExporter().DoPostExport(gameData, settings, fileSystem);

		string[] files = fileSystem.Directory.GetFiles($"{settings.AuxiliaryFilesPath}/GameAssemblies", "*", SearchOption.AllDirectories);
		using (Assert.Multiple())
		{
			await Assert.That(string.Join(' ', files.Select(path => Path.GetFileName(path)))).IsEqualTo("Intact.dll");
			await Assert.That(GetSkipped(gameData)).StartsWith("Assembly 'Damaged' could not be saved");
			await Assert.That(GetSkipped(gameData)).Contains("|An assembly in 'Nameless.dll' could not be saved: It has no name.");
		}
	}

	/// <summary>
	/// A loaded game can be exported again, for example after a setting was changed.
	/// </summary>
	[Test]
	public async Task SecondExportHasItsOwnReport()
	{
		GameData gameData = CreateGame(["Broken", "Text"]);
		new ScriptedExportHandler(CreateCollection).Export(gameData, "output", new VirtualFileSystem());

		new ExportHandler(new FullConfiguration()).Export(gameData, "output", new VirtualFileSystem());

		await Assert.That(GetSkipped(gameData)).IsEqualTo("");
	}

	/// <summary>
	/// An asset whose processing failed is not exported, not even with the setting that exports the data of unreadable assets.
	/// </summary>
	[Test]
	[Arguments(false)]
	[Arguments(true)]
	public async Task AssetThatWasTakenOutIsNotExported(bool exportUnreadableAssets)
	{
		GameData gameData = CreateGame(["Text", "Taken out"]);
		SkipReport.TakeOut(gameData.GameBundle.FetchAssets().Last());
		FullConfiguration settings = new();
		settings.ExportSettings.ExportUnreadableAssets = exportUnreadableAssets;
		VirtualFileSystem fileSystem = new();

		new ExportHandler(settings).Export(gameData, "output", fileSystem);

		string[] files = fileSystem.Directory.GetFiles("/output", "*", SearchOption.AllDirectories);
		using (Assert.Multiple())
		{
			await Assert.That(ListTextAssets(fileSystem)).IsEqualTo("Text");
			await Assert.That(files.Any(path => path.Contains("Taken out", StringComparison.Ordinal))).IsFalse();
		}
	}

	private static GameData CreateGame(string[] names)
	{
		GameBundle gameBundle = new();
		ProcessedAssetCollection collection = gameBundle.AddNewProcessedCollection("game", UnityVersion.V_2022);
		foreach (string name in names)
		{
			ITextAsset textAsset = collection.CreateTextAsset();
			textAsset.Name = name;
			textAsset.Script_C49 = "content";
		}
		return new GameData(gameBundle, collection.Version, new BaseManager(_ => { }), null);
	}

	private static AssemblyDefinition CreateAssembly(string? name)
	{
		AssemblyDefinition assembly = new(name, new Version(1, 0, 0, 0));
		assembly.Modules.Add(new ModuleDefinition($"{name ?? "Nameless"}.dll", KnownCorLibs.MsCorLib_v4_0_0_0));
		return assembly;
	}

	private static string ListTextAssets(VirtualFileSystem fileSystem)
	{
		return string.Join(' ', fileSystem.Directory.GetFiles(AssetsPath, "*", SearchOption.AllDirectories)
			.Where(path => !path.EndsWith(".meta", StringComparison.Ordinal))
			.Select(path => Path.GetFileNameWithoutExtension(path))
			.Order(StringComparer.Ordinal));
	}

	private static string GetSkipped(GameData gameData)
	{
		return string.Join('|', SkipReport.ForExport(gameData.GameBundle).GetItems().Select(item => item.ToString()));
	}

	/// <summary>
	/// Leaves every text asset to the regular exporter, except those whose name starts with "Broken".
	/// </summary>
	private static IExportCollection? CreateCollection(ITextAsset asset)
	{
		return asset.Name.String.StartsWith("Broken", StringComparison.Ordinal) ? throw new InvalidOperationException("Simulated failure.") : null;
	}

	private sealed class ScriptedExportHandler(Func<ITextAsset, IExportCollection?>? createCollection, params IPostExporter[] postExporters) : ExportHandler(new FullConfiguration())
	{
		protected override void BeforeExport(ProjectExporter projectExporter)
		{
			if (createCollection is not null)
			{
				projectExporter.OverrideExporter<ITextAsset>(new ScriptedExporter(createCollection));
			}
		}

		protected override IEnumerable<IPostExporter> GetPostExporters() => postExporters;
	}

	private sealed class ScriptedPostExporter(Action<FileSystem> action) : IPostExporter
	{
		public void DoPostExport(GameData gameData, FullConfiguration settings, FileSystem fileSystem) => action(fileSystem);
	}

	private sealed class ScriptedExporter(Func<ITextAsset, IExportCollection?> createCollection) : IAssetExporter
	{
		public bool TryCreateCollection(IUnityObjectBase asset, [NotNullWhen(true)] out IExportCollection? exportCollection)
		{
			exportCollection = createCollection((ITextAsset)asset);
			return exportCollection is not null;
		}

		public AssetType ToExportType(IUnityObjectBase asset) => AssetType.Meta;

		public bool ToUnknownExportType(Type type, out AssetType assetType)
		{
			assetType = AssetType.Meta;
			return true;
		}
	}

	private sealed class ThrowingExtractor : IContentExtractor
	{
		public bool TryCreateCollection(IUnityObjectBase asset, [NotNullWhen(true)] out ExportCollectionBase? exportCollection)
		{
			CreateCollection((ITextAsset)asset);
			exportCollection = null;
			return false;
		}
	}

	/// <summary>
	/// Fails to write one assembly, like for one with damaged metadata.
	/// </summary>
	private sealed class UnwritableAssemblyManager(string name) : BaseManager(_ => { }), IAssemblyManager
	{
		Stream IAssemblyManager.GetStreamForAssembly(AssemblyDefinition assembly)
		{
			return assembly.Name == name ? throw new InvalidOperationException("Simulated failure.") : GetStreamForAssembly(assembly);
		}
	}

	/// <summary>
	/// A file that can only be read up to some place.
	/// </summary>
	private sealed class CutOffStream(int readable) : MemoryStream(new byte[readable])
	{
		public override int Read(byte[] buffer, int offset, int count) => ThrowAtTheEnd(base.Read(buffer, offset, count));

		public override int Read(Span<byte> buffer) => ThrowAtTheEnd(base.Read(buffer));

		private static int ThrowAtTheEnd(int count) => count == 0 ? throw new IOException("Simulated damage.") : count;
	}

	/// <summary>
	/// A collection of some assets.
	/// </summary>
	private sealed class PairCollection : AssetsExportCollection<ITextAsset>
	{
		public PairCollection(ITextAsset main, params ITextAsset[] others) : base(new ScriptedExporter(_ => null), main)
		{
			foreach (ITextAsset other in others)
			{
				AddAsset(other);
			}
		}
	}
}
