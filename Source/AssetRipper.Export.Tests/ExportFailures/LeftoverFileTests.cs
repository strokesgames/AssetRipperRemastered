using AssetRipper.Assets;
using AssetRipper.Assets.Collections;
using AssetRipper.Export.Configuration;
using AssetRipper.Export.PrimaryContent;
using AssetRipper.Export.Tests.UnityPackages;
using AssetRipper.Export.UnityProjects;
using AssetRipper.Export.UnityProjects.Audio;
using AssetRipper.Export.UnityProjects.Project;
using AssetRipper.Export.UnityProjects.UnityPackages;
using AssetRipper.Import.Skipping;
using AssetRipper.IO.Files;
using AssetRipper.IO.Files.ResourceFiles;
using AssetRipper.IO.Files.Streams.Smart;
using AssetRipper.Primitives;
using AssetRipper.Processing;
using AssetRipper.Processing.Prefabs;
using AssetRipper.SourceGenerated.Classes.ClassID_49;
using AssetRipper.SourceGenerated.Classes.ClassID_74;
using AssetRipper.SourceGenerated.Classes.ClassID_83;
using AssetRipper.SourceGenerated.Extensions;

namespace AssetRipper.Export.Tests.ExportFailures;

/// <summary>
/// An asset that cannot be exported leaves no file behind, neither in the project nor in a Unity package.
/// </summary>
internal class LeftoverFileTests
{
	private const string ProjectPath = "/output/ExportedProject";

	[Test]
	public async Task ClipThatThrowsLeavesNoFile()
	{
		BrokenAssets assets = new();
		assets.AddClip("Broken", true);
		assets.AddClip("Intact", false);

		VirtualFileSystem fileSystem = ExportProject(assets, new ExportHandler(new FullConfiguration()));

		await Assert.That(ListAssetFiles(fileSystem)).IsEqualTo("/AnimationClip/Intact.anim|/AnimationClip/Intact.anim.meta");
	}

	[Test]
	public async Task PrefabThatThrowsLeavesNoFile()
	{
		BrokenAssets assets = new();
		assets.AddPrefab("Broken");
		assets.AddClip("Intact", false);

		VirtualFileSystem fileSystem = ExportProject(assets, new ExportHandler(new FullConfiguration()));

		await Assert.That(ListAssetFiles(fileSystem)).IsEqualTo("/AnimationClip/Intact.anim|/AnimationClip/Intact.anim.meta");
	}

	[Test]
	public async Task AssetsThatThrowAreNotInTheUnityPackage()
	{
		BrokenAssets assets = new();
		assets.AddClip("Broken Clip", true);
		assets.AddPrefab("Broken Prefab");
		assets.AddScene("Assets/Scenes/Broken Scene", "Object", true);
		assets.AddClip("Intact", false);
		string directory = Path.Combine(Path.GetTempPath(), "AssetRipperTests", $"{nameof(AssetsThatThrowAreNotInTheUnityPackage)}_{Guid.NewGuid():N}");
		Directory.CreateDirectory(directory);
		try
		{
			string packagePath = Path.Combine(directory, "Game.unitypackage");
			UnityPackageWriteResult result = UnityPackageExporter.Export(new ExportHandler(new FullConfiguration()), assets.CreateGameData(), packagePath);

			UnityPackageArchive archive = UnityPackageArchive.Read(File.ReadAllBytes(packagePath));
			using (Assert.Multiple())
			{
				await Assert.That(string.Join('|', archive.Items.Values.Select(item => item.Pathname))).IsEqualTo("Assets/AnimationClip/Intact.anim");
				await Assert.That(result.GeneratedMeta).IsEmpty();
			}
		}
		finally
		{
			Directory.Delete(directory, true);
		}
	}

	[Test]
	public async Task SceneThatThrowsLeavesNoFile()
	{
		BrokenAssets assets = new();
		assets.AddScene("Assets/Levels/Broken", "Object", true);
		assets.AddScene("Assets/Levels/Intact", "Other", false);

		VirtualFileSystem fileSystem = ExportProject(assets, new ExportHandler(new FullConfiguration()));

		await Assert.That(ListAssetFiles(fileSystem)).IsEqualTo("/Levels/Intact.unity|/Levels/Intact.unity.meta");
	}

	/// <summary>
	/// A component that cannot be exported does not take its scene or prefab with it.
	/// </summary>
	[Test]
	public async Task SceneAndPrefabAreExportedWithoutAComponentThatThrows()
	{
		BrokenAssets assets = new();
		assets.AddScene("Assets/Levels/Level", "Kept Object", false, true);
		assets.AddPrefabWithBrokenComponent("Kept Prefab");
		GameData gameData = assets.CreateGameData();
		VirtualFileSystem fileSystem = new();

		new ExportHandler(new FullConfiguration()).Export(gameData, "output", fileSystem);

		string scene = fileSystem.File.ReadAllText($"{ProjectPath}/Assets/Levels/Level.unity");
		string prefab = fileSystem.File.ReadAllText($"{ProjectPath}/Assets/GameObject/Kept Prefab.prefab");
		SkippedItem[] skipped = SkipReport.ForExport(gameData.GameBundle).GetItems();
		using (Assert.Multiple())
		{
			await Assert.That(scene).Contains("m_Name: Kept Object");
			await Assert.That(scene).DoesNotContain("PlayableDirector:");
			await Assert.That(prefab).Contains("m_Name: Child");
			await Assert.That(prefab).DoesNotContain("PlayableDirector:");
			await Assert.That(skipped).Count().IsEqualTo(2);
			await Assert.That(skipped.All(item => item.Name.StartsWith("PlayableDirector", StringComparison.Ordinal))).IsTrue();
		}
	}

	[Test]
	public async Task SceneThatThrowsKeepsTheFileOfAnotherSceneWithTheSamePath()
	{
		BrokenAssets assets = new();
		assets.AddScene("Assets/Levels/Level", "First", false);
		assets.AddScene("Assets/Levels/Level", "Second", true);

		VirtualFileSystem fileSystem = ExportProject(assets, new ExportHandler(new FullConfiguration()));

		using (Assert.Multiple())
		{
			await Assert.That(ListAssetFiles(fileSystem)).IsEqualTo("/Levels/Level.unity|/Levels/Level.unity.meta");
			await Assert.That(fileSystem.File.ReadAllText($"{ProjectPath}/Assets/Levels/Level.unity")).Contains("m_Name: First");
		}
	}

	[Test]
	public async Task SceneIsDeletedWhenItsMetaFileCannotBeWritten()
	{
		BrokenAssets assets = new();
		assets.AddScene("Assets/Levels/Broken", "Object", false);

		VirtualFileSystem fileSystem = ExportProject(assets, new ReplacingExportHandler<IUnityObjectBase>(asset => asset.MainAsset is SceneHierarchyObject hierarchy
			? new SceneWithoutGuidExportCollection(new SceneYamlExporter(), hierarchy)
			: null));

		await Assert.That(ListAssetFiles(fileSystem)).IsEqualTo("");
	}

	/// <summary>
	/// Manager assets are written to a fixed path, so a later one with the same type goes to the same file.
	/// </summary>
	[Test]
	public async Task AssetThatThrowsKeepsAFileThatAnotherAssetWroteToTheSamePath()
	{
		BrokenAssets assets = new();
		assets.AddClip("First", false);
		assets.AddClip("Second", true);

		VirtualFileSystem fileSystem = ExportProject(assets, new ReplacingExportHandler<IAnimationClip>(clip => new ManagerExportCollection(new DefaultYamlExporter(), clip)));

		await Assert.That(fileSystem.File.ReadAllText($"{ProjectPath}/ProjectSettings/AnimationClip.asset")).Contains("m_Name: First");
	}

	[Test]
	public async Task AssetIsDeletedWhenItsMetaFileCannotBeWritten()
	{
		BrokenAssets assets = new();
		IAnimationClip clip = assets.AddClip("Broken", true);
		assets.AddTextAsset("Importer cannot be created");
		assets.AddTextAsset("Importer cannot be written");

		VirtualFileSystem fileSystem = ExportProject(assets, new ReplacingExportHandler<ITextAsset>(textAsset => new BrokenImporterExportCollection(
			new PartialExporter(PartialExporter.Outcome.Success), textAsset, textAsset.Name == "Importer cannot be written" ? clip : null)));

		await Assert.That(ListAssetFiles(fileSystem)).IsEqualTo("");
	}

	[Test]
	[Arguments(PartialExporter.Outcome.Exception, "")]
	[Arguments(PartialExporter.Outcome.Failure, "")]
	[Arguments(PartialExporter.Outcome.Success, "/TextAsset/Text.bytes|/TextAsset/Text.bytes.meta")]
	public async Task FileIsKeptOnlyWhenItsExporterSucceeds(PartialExporter.Outcome outcome, string expected)
	{
		BrokenAssets assets = new();
		assets.AddTextAsset("Text");
		assets.AddClip("Intact", false);

		VirtualFileSystem fileSystem = ExportProject(assets, new ReplacingExportHandler<ITextAsset>(textAsset => new TextExportCollection(new PartialExporter(outcome), textAsset)));

		await Assert.That(ListAssetFiles(fileSystem)).IsEqualTo(string.Join('|', new string[] { "/AnimationClip/Intact.anim", "/AnimationClip/Intact.anim.meta", expected }.Where(s => s.Length > 0)));
	}

	[Test]
	[Arguments(PartialExporter.Outcome.Exception, "")]
	[Arguments(PartialExporter.Outcome.Success, "/AudioClip/Clip.audioclip|/AudioClip/Clip.audioclip.meta|/AudioClip/Clip.audioclip.resS")]
	public async Task AudioDataIsDeletedWithItsClip(PartialExporter.Outcome outcome, string expected)
	{
		BrokenAssets assets = new();
		assets.Collection.Bundle.AddResource(new ResourceFile(SmartStream.CreateMemory([1, 2, 3, 4]), "sounds.resource", "sounds.resource"));
		IAudioClip audioClip = assets.Collection.CreateAudioClip();
		audioClip.Name = "Clip";
		audioClip.Resource!.Source = "sounds.resource";
		audioClip.Resource.Size = 4;

		VirtualFileSystem fileSystem = ExportProject(assets, new ReplacingExportHandler<IAudioClip>(clip => new YamlAudioExportCollection(new PartialExporter(outcome), clip)));

		await Assert.That(ListAssetFiles(fileSystem)).IsEqualTo(expected);
	}

	[Test]
	[Arguments(PartialExporter.Outcome.Exception, "")]
	[Arguments(PartialExporter.Outcome.Failure, "")]
	[Arguments(PartialExporter.Outcome.Success, "/TextAsset/Text.asset")]
	public async Task PrimaryContentFileIsKeptOnlyWhenItsExtractorSucceeds(PartialExporter.Outcome outcome, string expected)
	{
		BrokenAssets assets = new();
		assets.AddTextAsset("Text");
		assets.AddTextAsset("Other");
		GameData gameData = assets.CreateGameData();
		FullConfiguration settings = new();
		settings.ExportRootPath = ProjectPath;
		VirtualFileSystem fileSystem = new();
		PrimaryContentExporter exporter = PrimaryContentExporter.CreateDefault(gameData, settings);
		exporter.RegisterHandler<ITextAsset>(new PartialContentExtractor(outcome));

		exporter.Export(gameData.GameBundle, settings, fileSystem);

		await Assert.That(string.Join('|', ListAssetFiles(fileSystem).Split('|').Where(path => path.EndsWith("/Text.asset", StringComparison.Ordinal)))).IsEqualTo(expected);
	}

	[Test]
	[Arguments(PartialExporter.Outcome.Exception, "")]
	[Arguments(PartialExporter.Outcome.Success, "/Text.asset|/Text.asset.meta")]
	public async Task NamedAssetFileIsKeptOnlyWhenItsExporterSucceeds(PartialExporter.Outcome outcome, string expected)
	{
		BrokenAssets assets = new();
		assets.AddTextAsset("Text");

		VirtualFileSystem fileSystem = ExportProject(assets, new ReplacingExportHandler<ITextAsset>(textAsset => new NamedExportCollection(new PartialExporter(outcome), textAsset)));

		await Assert.That(ListAssetFiles(fileSystem)).IsEqualTo(expected);
	}

	[Test]
	[Arguments(PartialExporter.Outcome.Exception, "")]
	[Arguments(PartialExporter.Outcome.Failure, "")]
	[Arguments(PartialExporter.Outcome.Success, "/Named.asset")]
	public async Task NamedPrimaryContentFileIsKeptOnlyWhenItsExtractorSucceeds(PartialExporter.Outcome outcome, string expected)
	{
		VirtualFileSystem fileSystem = new();
		NamedContentCollection collection = new(new PartialContentExtractor(outcome), new BrokenAssets().AddTextAsset("Text"));

		if (outcome is PartialExporter.Outcome.Exception)
		{
			await Assert.That(() => collection.Export(ProjectPath, fileSystem)).Throws<InvalidOperationException>();
		}
		else
		{
			collection.Export(ProjectPath, fileSystem);
		}

		await Assert.That(ListAssetFiles(fileSystem)).IsEqualTo(expected);
	}

	private static VirtualFileSystem ExportProject(BrokenAssets assets, ExportHandler handler)
	{
		VirtualFileSystem fileSystem = new();
		try
		{
			handler.Export(assets.CreateGameData(), "output", fileSystem);
		}
		catch (EveryCollectionFailedException)
		{
			// Only the files matter here.
		}
		return fileSystem;
	}

	/// <summary>
	/// The paths of the exported files relative to the Assets folder.
	/// </summary>
	private static string ListAssetFiles(VirtualFileSystem fileSystem)
	{
		const string AssetsPath = $"{ProjectPath}/Assets";
		return !fileSystem.Directory.Exists(AssetsPath) ? "" : string.Join('|', fileSystem.Directory.GetFiles(AssetsPath, "*", SearchOption.AllDirectories)
			.Select(path => path[AssetsPath.Length..])
			.Order(StringComparer.Ordinal));
	}

	/// <summary>
	/// Replaces the export collection of one asset type.
	/// </summary>
	/// <param name="createCollection">Creates the collection of an asset, or null to leave it to the regular exporter.</param>
	private sealed class ReplacingExportHandler<T>(Func<T, IExportCollection?> createCollection) : ExportHandler(new FullConfiguration()) where T : class, IUnityObjectBase
	{
		protected override void BeforeExport(ProjectExporter projectExporter)
		{
			projectExporter.OverrideExporter<T>(new ReplacingExporter<T>(createCollection));
		}
	}

	private sealed class ReplacingExporter<T>(Func<T, IExportCollection?> createCollection) : IAssetExporter where T : class, IUnityObjectBase
	{
		public bool TryCreateCollection(IUnityObjectBase asset, [NotNullWhen(true)] out IExportCollection? exportCollection)
		{
			exportCollection = asset is T typedAsset ? createCollection(typedAsset) : null;
			return exportCollection is not null;
		}

		public AssetType ToExportType(IUnityObjectBase asset) => AssetType.Meta;

		public bool ToUnknownExportType(Type type, out AssetType assetType)
		{
			assetType = AssetType.Meta;
			return true;
		}
	}

	/// <summary>
	/// Writes a part of a file, like an encoder that streams its output, and then ends in the given way.
	/// </summary>
	internal sealed class PartialExporter(PartialExporter.Outcome outcome) : IAssetExporter
	{
		/// <summary>
		/// How the export of an asset ends.
		/// </summary>
		public enum Outcome
		{
			Success,
			Failure,
			Exception,
		}

		public bool TryCreateCollection(IUnityObjectBase asset, [NotNullWhen(true)] out IExportCollection? exportCollection)
		{
			exportCollection = null;
			return false;
		}

		public bool Export(IExportContainer container, IUnityObjectBase asset, string path, FileSystem fileSystem) => WriteFile(path, fileSystem, outcome);

		public AssetType ToExportType(IUnityObjectBase asset) => AssetType.Meta;

		public bool ToUnknownExportType(Type type, out AssetType assetType)
		{
			assetType = AssetType.Meta;
			return true;
		}

		public static bool WriteFile(string path, FileSystem fileSystem, Outcome outcome)
		{
			using Stream stream = fileSystem.File.Create(path);
			stream.WriteByte(1);
			return outcome switch
			{
				Outcome.Success => true,
				Outcome.Failure => false,
				_ => throw new InvalidOperationException("Simulated failure."),
			};
		}
	}

	/// <summary>
	/// Exports one text asset partially, and the others completely, so the export itself does not fail.
	/// </summary>
	private sealed class PartialContentExtractor(PartialExporter.Outcome outcome) : IContentExtractor
	{
		public bool TryCreateCollection(IUnityObjectBase asset, [NotNullWhen(true)] out ExportCollectionBase? exportCollection)
		{
			exportCollection = new SingleExportCollection<IUnityObjectBase>(this, asset);
			return true;
		}

		public bool Export(IUnityObjectBase asset, string filePath, FileSystem fileSystem)
		{
			return PartialExporter.WriteFile(filePath, fileSystem, ((ITextAsset)asset).Name == "Text" ? outcome : PartialExporter.Outcome.Success);
		}
	}

	private class TextExportCollection(IAssetExporter exporter, ITextAsset asset) : AssetExportCollection<ITextAsset>(exporter, asset)
	{
		protected override string GetExportExtension(IUnityObjectBase asset) => "bytes";
	}

	/// <summary>
	/// Fails after the asset file was written, while its importer is created or written.
	/// </summary>
	/// <param name="exporter">Writes the asset file.</param>
	/// <param name="asset">The asset.</param>
	/// <param name="importer">An object that cannot be written, or null to fail before.</param>
	private sealed class BrokenImporterExportCollection(IAssetExporter exporter, ITextAsset asset, IUnityObjectBase? importer) : TextExportCollection(exporter, asset)
	{
		protected override IUnityObjectBase CreateImporter(IExportContainer container)
		{
			return importer ?? throw new InvalidOperationException("Simulated failure.");
		}
	}

	/// <summary>
	/// Writes its asset through <see cref="ExportCollection"/>'s helper for a given folder and name.
	/// </summary>
	private sealed class NamedExportCollection(IAssetExporter exporter, ITextAsset asset) : AssetExportCollection<ITextAsset>(exporter, asset)
	{
		public override bool Export(IExportContainer container, string projectDirectory, FileSystem fileSystem)
		{
			ExportAsset(container, CreateImporter(container), Asset, fileSystem.Path.Join(projectDirectory, AssetsKeyword), "Text", fileSystem);
			return true;
		}
	}

	/// <inheritdoc cref="NamedExportCollection"/>
	private sealed class NamedContentCollection(IContentExtractor extractor, ITextAsset asset) : SingleExportCollection<ITextAsset>(extractor, asset)
	{
		public override bool Export(string projectDirectory, FileSystem fileSystem)
		{
			ExportAsset(Asset, fileSystem.Path.Join(projectDirectory, "Assets"), "Named", fileSystem);
			return true;
		}
	}

	/// <summary>
	/// A meta file cannot be made without a GUID.
	/// </summary>
	private sealed class SceneWithoutGuidExportCollection(IAssetExporter exporter, SceneHierarchyObject hierarchy) : SceneExportCollection(exporter, hierarchy)
	{
		public override UnityGuid GUID => UnityGuid.Zero;
	}
}
