using AssetRipper.Assets;
using AssetRipper.Assets.Bundles;
using AssetRipper.Assets.Collections;
using AssetRipper.Export.Configuration;
using AssetRipper.Export.PrimaryContent;
using AssetRipper.Export.UnityProjects;
using AssetRipper.Import.Structure.Assembly.Managers;
using AssetRipper.IO.Files;
using AssetRipper.Primitives;
using AssetRipper.Processing;
using AssetRipper.SourceGenerated.Classes.ClassID_49;
using AssetRipper.SourceGenerated.Extensions;

namespace AssetRipper.Export.Tests.ExportFailures;

/// <summary>
/// An asset that cannot be exported does not keep the assets after it from being exported.
/// </summary>
internal class FailingCollectionTests
{
	private const string FailingName = "Text1";

	[Test]
	public async Task ProjectExportContinuesAfterACollectionThatThrows()
	{
		VirtualFileSystem fileSystem = new();
		new FailingExportHandler(new InvalidOperationException("Simulated failure.")).Export(CreateGame(), "output", fileSystem);

		await Assert.That(GetTextAssets(fileSystem)).IsEqualTo("Text0 Text2");
	}

	[Test]
	public async Task ProjectExportEndsWhenItIsCancelledInsideACollection()
	{
		VirtualFileSystem fileSystem = new();
		FailingExportHandler handler = new(new OperationCanceledException());

		await Assert.That(() => handler.Export(CreateGame(), "output", fileSystem)).Throws<OperationCanceledException>();
		await Assert.That(GetTextAssets(fileSystem)).IsEqualTo("Text0");
	}

	[Test]
	public async Task PrimaryContentExportContinuesAfterACollectionThatThrows()
	{
		VirtualFileSystem fileSystem = new();
		ExportPrimaryContent(fileSystem, new InvalidOperationException("Simulated failure."));

		await Assert.That(GetTextAssets(fileSystem)).IsEqualTo("Text0 Text2");
	}

	[Test]
	public async Task PrimaryContentExportEndsWhenItIsCancelledInsideACollection()
	{
		VirtualFileSystem fileSystem = new();

		await Assert.That(() => ExportPrimaryContent(fileSystem, new OperationCanceledException())).Throws<OperationCanceledException>();
		await Assert.That(GetTextAssets(fileSystem)).IsEqualTo("Text0");
	}

	private static void ExportPrimaryContent(VirtualFileSystem fileSystem, Exception exception)
	{
		GameData gameData = CreateGame();
		FullConfiguration settings = new();
		settings.ExportRootPath = "/output";
		PrimaryContentExporter exporter = PrimaryContentExporter.CreateDefault(gameData, settings);
		exporter.RegisterHandler<ITextAsset>(new FailingContentExtractor(exception));
		exporter.Export(gameData.GameBundle, settings, fileSystem);
	}

	private static GameData CreateGame()
	{
		ProcessedAssetCollection collection = AssetCreator.CreateCollection(UnityVersion.V_2022);
		for (int i = 0; i < 3; i++)
		{
			ITextAsset textAsset = collection.CreateTextAsset();
			textAsset.Name = $"Text{i}";
			textAsset.Script_C49 = "content";
		}
		return new GameData((GameBundle)collection.Bundle, collection.Version, new BaseManager((s) => { }), null);
	}

	/// <summary>
	/// The names of the exported text assets, in order.
	/// </summary>
	private static string GetTextAssets(VirtualFileSystem fileSystem)
	{
		return string.Join(' ', fileSystem.Directory.GetFiles("/output", "*", SearchOption.AllDirectories)
			.Where(path => !path.EndsWith(".meta", StringComparison.Ordinal))
			.Select(path => Path.GetFileNameWithoutExtension(path))
			.Where(name => name.StartsWith("Text", StringComparison.Ordinal))
			.Order(StringComparer.Ordinal));
	}

	private sealed class FailingExportHandler(Exception exception) : ExportHandler(new FullConfiguration())
	{
		protected override void BeforeExport(ProjectExporter projectExporter)
		{
			projectExporter.OverrideExporter<ITextAsset>(new FailingAssetExporter(exception));
		}
	}

	/// <summary>
	/// Throws for one text asset and leaves the others to the regular exporter.
	/// </summary>
	private sealed class FailingAssetExporter(Exception exception) : IAssetExporter
	{
		public bool TryCreateCollection(IUnityObjectBase asset, [NotNullWhen(true)] out IExportCollection? exportCollection)
		{
			exportCollection = asset is ITextAsset { Name.String: FailingName } ? new AssetExportCollection<IUnityObjectBase>(this, asset) : null;
			return exportCollection is not null;
		}

		public bool Export(IExportContainer container, IUnityObjectBase asset, string path, FileSystem fileSystem) => throw exception;

		public AssetType ToExportType(IUnityObjectBase asset) => AssetType.Meta;

		public bool ToUnknownExportType(Type type, out AssetType assetType)
		{
			assetType = AssetType.Meta;
			return true;
		}
	}

	/// <inheritdoc cref="FailingAssetExporter"/>
	private sealed class FailingContentExtractor(Exception exception) : IContentExtractor
	{
		public bool TryCreateCollection(IUnityObjectBase asset, [NotNullWhen(true)] out ExportCollectionBase? exportCollection)
		{
			exportCollection = asset is ITextAsset { Name.String: FailingName } ? new SingleExportCollection<IUnityObjectBase>(this, asset) : null;
			return exportCollection is not null;
		}

		public bool Export(IUnityObjectBase asset, string filePath, FileSystem fileSystem) => throw exception;
	}
}
