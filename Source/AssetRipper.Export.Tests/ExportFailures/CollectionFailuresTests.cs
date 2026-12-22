using AssetRipper.Assets;
using AssetRipper.Assets.Bundles;
using AssetRipper.Assets.Collections;
using AssetRipper.Export.Configuration;
using AssetRipper.Export.PrimaryContent;
using AssetRipper.Export.UnityProjects;
using AssetRipper.Import.Logging;
using AssetRipper.Import.Structure.Assembly.Managers;
using AssetRipper.IO.Files;
using AssetRipper.Primitives;
using AssetRipper.Processing;
using AssetRipper.SourceGenerated.Classes.ClassID_49;
using AssetRipper.SourceGenerated.Extensions;
using TUnit.Assertions.Enums;

namespace AssetRipper.Export.Tests.ExportFailures;

/// <summary>
/// The collections that throw are counted, and an export in which every collection throws fails.
/// </summary>
internal class CollectionFailuresTests
{
	private const int AssetCount = 3;
	private const string Throwing = "Text0";
	private const string ReturningFalse = "Text1";

	[Test]
	public async Task ProjectExportCountsOnlyTheCollectionsThatThrow()
	{
		using ExportControl control = new();
		ScriptedExportHandler handler = new(ThrowOrReturnFalse);

		handler.Export(CreateGame(), "output", new VirtualFileSystem(), control);

		ExportControlSnapshot snapshot = control.GetSnapshot();
		using (Assert.Multiple())
		{
			await Assert.That(snapshot.Failed).IsEqualTo(1);
			await Assert.That(snapshot.Attempted).IsEqualTo(AssetCount);
		}
	}

	[Test]
	public async Task PrimaryContentExportCountsOnlyTheCollectionsThatThrow()
	{
		List<(int Failed, int Attempted)> reports = [];

		ExportPrimaryContent(ThrowOrReturnFalse, (failed, attempted) => reports.Add((failed, attempted)));

		await Assert.That(reports).IsEquivalentTo([(1, AssetCount)], CollectionOrdering.Matching);
	}

	[Test]
	public async Task ProjectExportFailsAfterTheLastCollectionWhenEveryCollectionThrows()
	{
		using ExportControl control = new();
		List<string> attempted = [];
		VirtualFileSystem fileSystem = new();
		ScriptedExportHandler handler = new(name => Throw(name, attempted));

		EveryCollectionFailedException? exception = await Assert.That(() => handler.Export(CreateGame(), "output", fileSystem, control)).Throws<EveryCollectionFailedException>();

		using (Assert.Multiple())
		{
			await Assert.That(exception!.Message).IsEqualTo("3 of 3 collections could not be exported. The first error was: Text0 is broken.");
			await Assert.That(exception.InnerException).IsTypeOf<InvalidOperationException>();
			await Assert.That(attempted).IsEquivalentTo(["Text0", "Text1", "Text2"], CollectionOrdering.Matching);
			await Assert.That(control.GetSnapshot().Failed).IsEqualTo(AssetCount);
			await Assert.That(fileSystem.File.Exists("/output/ExportedProject/ProjectSettings/ProjectVersion.txt")).IsFalse()
				.Because("the post-exporters do not run after a failed export");
		}
	}

	[Test]
	public async Task PrimaryContentExportFailsAfterTheLastCollectionWhenEveryCollectionThrows()
	{
		List<string> attempted = [];

		await Assert.That(() => ExportPrimaryContent(name => Throw(name, attempted), null)).Throws<EveryCollectionFailedException>();

		await Assert.That(attempted).IsEquivalentTo(["Text0", "Text1", "Text2"], CollectionOrdering.Matching);
	}

	[Test]
	public async Task ExportDoesNotFailWhenNoCollectionThrows()
	{
		using ExportControl control = new();
		ScriptedExportHandler handler = new(_ => false);

		await Assert.That(() => handler.Export(CreateGame(), "output", new VirtualFileSystem(), control)).ThrowsNothing()
			.Because("a collection that returns false is only a warning, also when every collection does");
		await Assert.That(() => ExportPrimaryContent(_ => false, null)).ThrowsNothing();
		await Assert.That(control.GetSnapshot().Failed).IsEqualTo(0);
	}

	// The logger is shared by every test, so these tests must not overlap any other.
	[Test]
	[NotInParallel]
	public async Task OneClosingWarningSaysHowManyCollectionsThrew()
	{
		List<string> project = CaptureSummaries(() => new ScriptedExportHandler(ThrowOrReturnFalse).Export(CreateGame(), "output", new VirtualFileSystem()));
		List<string> primaryContent = CaptureSummaries(() => ExportPrimaryContent(ThrowOrReturnFalse, null));

		string[] expected = ["1 of 3 collections could not be exported; see the errors above."];
		using (Assert.Multiple())
		{
			await Assert.That(project).IsEquivalentTo(expected);
			await Assert.That(primaryContent).IsEquivalentTo(expected);
		}
	}

	[Test]
	[NotInParallel]
	public async Task NoClosingWarningIsLoggedWhenNoCollectionThrows()
	{
		List<string> summaries = CaptureSummaries(() =>
		{
			new ScriptedExportHandler(_ => false).Export(CreateGame(), "output", new VirtualFileSystem());
			ExportPrimaryContent(_ => false, null);
		});

		await Assert.That(summaries).IsEmpty();
	}

	private static bool ThrowOrReturnFalse(string name)
	{
		return name switch
		{
			Throwing => throw new InvalidOperationException("Simulated failure."),
			ReturningFalse => false,
			_ => true,
		};
	}

	private static bool Throw(string name, List<string> attempted)
	{
		attempted.Add(name);
		throw new InvalidOperationException($"{name} is broken.");
	}

	private static List<string> CaptureSummaries(Action export)
	{
		WarningCollector collector = new();
		Logger.Add(collector);
		try
		{
			export();
		}
		finally
		{
			Logger.Remove(collector);
		}
		return collector.Warnings.Where(message => message.Contains("collections could not be exported", StringComparison.Ordinal)).ToList();
	}

	private static void ExportPrimaryContent(Func<string, bool> export, Action<int, int>? onFailure)
	{
		GameData gameData = CreateGame();
		FullConfiguration settings = new();
		settings.ExportRootPath = "/output";
		PrimaryContentExporter exporter = PrimaryContentExporter.CreateDefault(gameData, settings);
		exporter.RegisterHandler<ITextAsset>(new ScriptedContentExtractor(export));
		exporter.EventExportCollectionFailed += onFailure;
		exporter.Export(gameData.GameBundle, settings, new VirtualFileSystem());
	}

	private static GameData CreateGame()
	{
		ProcessedAssetCollection collection = AssetCreator.CreateCollection(UnityVersion.V_2022);
		for (int i = 0; i < AssetCount; i++)
		{
			ITextAsset textAsset = collection.CreateTextAsset();
			textAsset.Name = $"Text{i}";
			textAsset.Script_C49 = "content";
		}
		return new GameData((GameBundle)collection.Bundle, collection.Version, new BaseManager((s) => { }), null);
	}

	private sealed class ScriptedExportHandler(Func<string, bool> export) : ExportHandler(new FullConfiguration())
	{
		protected override void BeforeExport(ProjectExporter projectExporter)
		{
			projectExporter.OverrideExporter<ITextAsset>(new ScriptedAssetExporter(export));
		}
	}

	/// <summary>
	/// Decides by the name of a text asset whether its export throws, returns false or returns true.
	/// </summary>
	private sealed class ScriptedAssetExporter(Func<string, bool> export) : IAssetExporter
	{
		public bool TryCreateCollection(IUnityObjectBase asset, [NotNullWhen(true)] out IExportCollection? exportCollection)
		{
			exportCollection = new AssetExportCollection<IUnityObjectBase>(this, asset);
			return true;
		}

		public bool Export(IExportContainer container, IUnityObjectBase asset, string path, FileSystem fileSystem) => export(((ITextAsset)asset).Name);

		public AssetType ToExportType(IUnityObjectBase asset) => AssetType.Meta;

		public bool ToUnknownExportType(Type type, out AssetType assetType)
		{
			assetType = AssetType.Meta;
			return true;
		}
	}

	/// <inheritdoc cref="ScriptedAssetExporter"/>
	private sealed class ScriptedContentExtractor(Func<string, bool> export) : IContentExtractor
	{
		public bool TryCreateCollection(IUnityObjectBase asset, [NotNullWhen(true)] out ExportCollectionBase? exportCollection)
		{
			exportCollection = new SingleExportCollection<IUnityObjectBase>(this, asset);
			return true;
		}

		public bool Export(IUnityObjectBase asset, string filePath, FileSystem fileSystem) => export(((ITextAsset)asset).Name);
	}

	/// <summary>
	/// Keeps the warnings that are logged while it is registered.
	/// </summary>
	private sealed class WarningCollector : ILogger
	{
		public List<string> Warnings { get; } = [];

		public void Log(LogType type, LogCategory category, string message)
		{
			if (type == LogType.Warning)
			{
				Warnings.Add(message);
			}
		}

		public void BlankLine(int numLines)
		{
		}
	}
}
