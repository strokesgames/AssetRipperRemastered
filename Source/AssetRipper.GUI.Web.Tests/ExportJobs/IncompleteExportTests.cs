using AssetRipper.Assets;
using AssetRipper.Assets.Bundles;
using AssetRipper.Assets.Collections;
using AssetRipper.Export.Configuration;
using AssetRipper.Export.UnityProjects;
using AssetRipper.GUI.Localizations;
using AssetRipper.GUI.Web.ExportJobs;
using AssetRipper.Import.Structure.Assembly.Managers;
using AssetRipper.IO.Files;
using AssetRipper.Primitives;
using AssetRipper.Processing;
using AssetRipper.SourceGenerated.Classes.ClassID_238;
using AssetRipper.SourceGenerated.Classes.ClassID_49;
using AssetRipper.SourceGenerated.Extensions;
using System.Text;

namespace AssetRipper.GUI.Web.Tests.ExportJobs;

/// <summary>
/// Runs exports in which some or all collections throw through <see cref="ExportJobRunner"/>.
/// </summary>
internal class IncompleteExportTests
{
	private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);

	[Test]
	public async Task PartlyFailedUnityProjectExportSucceedsAndStatesTheCount()
	{
		ExportJobRunner runner = new();
		using TempFolder temp = new(nameof(PartlyFailedUnityProjectExportSucceedsAndStatesTheCount));
		string destination = Path.Combine(temp.FullName, "Export");
		GameData gameData = CreateTextAssetGame();

		ExportJobStatus final = await runner.RunAsync(destination, (control, staging) => new FailingExportHandler("Text1").Export(gameData, staging, LocalFileSystem.Instance, control)).WaitAsync(Timeout);

		using (Assert.Multiple())
		{
			await Assert.That(final.State).IsEqualTo(ExportJobState.Succeeded);
			await Assert.That(final.Failed).IsEqualTo(1);
			await Assert.That(final.Message).IsEqualTo($"The export finished in '{destination}'. It is incomplete: 1 of 3 collections could not be exported; see the log for the errors.");
			await Assert.That(ListFiles(destination, "Text*.txt")).IsEqualTo("Text0.txt|Text2.txt");
			await Assert.That(File.Exists(Path.Combine(destination, "ExportedProject", "ProjectSettings", "ProjectVersion.txt"))).IsTrue()
				.Because("the post-exporters still run");
			await Assert.That(runner.GetStatus()).IsEqualTo(final);
		}
	}

	[Test]
	public async Task CompletelyFailedUnityProjectExportFails()
	{
		ExportJobRunner runner = new();
		using TempFolder temp = new(nameof(CompletelyFailedUnityProjectExportFails));
		string destination = Path.Combine(temp.FullName, "Export");
		GameData gameData = CreateTextAssetGame();

		ExportJobStatus final = await runner.RunAsync(destination, (control, staging) => new FailingExportHandler("Text").Export(gameData, staging, LocalFileSystem.Instance, control)).WaitAsync(Timeout);

		using (Assert.Multiple())
		{
			await Assert.That(final.State).IsEqualTo(ExportJobState.Failed);
			await Assert.That(final.Failed).IsEqualTo(3);
			await Assert.That(final.Message).StartsWith("The export failed: 3 of 3 collections could not be exported. The first error was: Simulated failure.");
			await Assert.That(final.Message).Contains(destination);
			await Assert.That(temp.ListEntries()).IsEqualTo("Export");
		}
	}

	[Test]
	public async Task PartlyFailedPrimaryContentExportSucceedsAndStatesTheCount()
	{
		ExportJobRunner runner = new();
		using TempFolder temp = new(nameof(PartlyFailedPrimaryContentExportSucceedsAndStatesTheCount));
		string destination = Path.Combine(temp.FullName, "Export");
		ProcessedAssetCollection collection = AssetCreator.CreateCollection(UnityVersion.V_2022);
		AddBrokenNavMesh(collection, "Broken");
		AddTextAsset(collection, "Text");
		GameData gameData = CreateGameData(collection);

		ExportJobStatus final = await runner.RunAsync(destination, (control, staging) => PrimaryContentExportJob.Export(gameData, new FullConfiguration(), staging, LocalFileSystem.Instance, control)).WaitAsync(Timeout);

		using (Assert.Multiple())
		{
			await Assert.That(final.State).IsEqualTo(ExportJobState.Succeeded);
			await Assert.That(final.Failed).IsEqualTo(1);
			await Assert.That(final.Message).IsEqualTo($"The export finished in '{destination}'. It is incomplete: 1 of 2 collections could not be exported; see the log for the errors.");
			await Assert.That(ListFiles(destination, "*")).IsEqualTo("Text.bytes");
		}
	}

	[Test]
	public async Task CompletelyFailedPrimaryContentExportFails()
	{
		ExportJobRunner runner = new();
		using TempFolder temp = new(nameof(CompletelyFailedPrimaryContentExportFails));
		string destination = Path.Combine(temp.FullName, "Export");
		ProcessedAssetCollection collection = AssetCreator.CreateCollection(UnityVersion.V_2022);
		AddBrokenNavMesh(collection, "First");
		AddBrokenNavMesh(collection, "Second");
		GameData gameData = CreateGameData(collection);

		ExportJobStatus final = await runner.RunAsync(destination, (control, staging) => PrimaryContentExportJob.Export(gameData, new FullConfiguration(), staging, LocalFileSystem.Instance, control)).WaitAsync(Timeout);

		using (Assert.Multiple())
		{
			await Assert.That(final.State).IsEqualTo(ExportJobState.Failed);
			await Assert.That(final.Failed).IsEqualTo(2);
			await Assert.That(final.Message).StartsWith("The export failed: 2 of 2 collections could not be exported.");
			await Assert.That(ListFiles(destination, "*")).IsEqualTo("");
		}
	}

	[Test]
	public async Task PartlyFailedUnityPackageExportReplacesThePackageAndSaysThatItIsIncomplete()
	{
		ExportJobRunner runner = new();
		using TempFolder temp = new(nameof(PartlyFailedUnityPackageExportReplacesThePackageAndSaysThatItIsIncomplete));
		string packagePath = Path.Combine(temp.FullName, "ExportedProject.unitypackage");
		File.WriteAllText(packagePath, "old package");

		string? written = await UnityPackageExport.ExportAsync(CreateTextAssetGame(), new FailingExportHandler("Text1"), temp.FullName, () => Task.FromResult(true), runner).WaitAsync(Timeout);

		ExportJobStatus final = runner.GetStatus();
		byte[] package = File.ReadAllBytes(packagePath);
		using (Assert.Multiple())
		{
			await Assert.That(written).IsEqualTo(packagePath);
			await Assert.That(final.State).IsEqualTo(ExportJobState.Succeeded);
			await Assert.That(final.Failed).IsEqualTo(1).Because("the packing phase has its own progress but keeps the count");
			await Assert.That(final.Message).IsEqualTo($"The export finished: '{packagePath}'. It is incomplete: 1 of 3 collections could not be exported; see the log for the errors.");
			await Assert.That(package[0] == 0x1F && package[1] == 0x8B).IsTrue().Because("the new package is a gzip file");
			await Assert.That(temp.ListEntries()).IsEqualTo("ExportedProject.unitypackage");
		}
	}

	[Test]
	public async Task CompletelyFailedUnityPackageExportKeepsTheExistingPackage()
	{
		ExportJobRunner runner = new();
		using TempFolder temp = new(nameof(CompletelyFailedUnityPackageExportKeepsTheExistingPackage));
		string packagePath = Path.Combine(temp.FullName, "ExportedProject.unitypackage");
		File.WriteAllText(packagePath, "old package");

		string? written = await UnityPackageExport.ExportAsync(CreateTextAssetGame(), new FailingExportHandler("Text"), temp.FullName, () => Task.FromResult(true), runner).WaitAsync(Timeout);

		ExportJobStatus final = runner.GetStatus();
		using (Assert.Multiple())
		{
			await Assert.That(written).IsNull();
			await Assert.That(final.State).IsEqualTo(ExportJobState.Failed);
			await Assert.That(final.Failed).IsEqualTo(3);
			await Assert.That(final.Message).StartsWith("The export failed: 3 of 3 collections could not be exported.");
			await Assert.That(File.ReadAllText(packagePath)).IsEqualTo("old package");
			await Assert.That(temp.ListEntries()).IsEqualTo("ExportedProject.unitypackage");
		}
	}

	[Test]
	public async Task RunningExportReportsTheFailuresSoFar()
	{
		ExportJobRunner runner = new();
		using TempFolder temp = new(nameof(RunningExportReportsTheFailuresSoFar));
		GameData gameData = CreateTextAssetGame();
		List<int> failed = [];

		ExportJobStatus final = await runner.RunAsync(Path.Combine(temp.FullName, "Export"), (control, staging) =>
		{
			control.ProgressReported += (_, _) => failed.Add(runner.GetStatus().Failed);
			new FailingExportHandler("Text1").Export(gameData, staging, LocalFileSystem.Instance, control);
		}).WaitAsync(Timeout);

		using (Assert.Multiple())
		{
			await Assert.That(string.Join(' ', failed)).IsEqualTo("0 1 1");
			await Assert.That(final.Failed).IsEqualTo(1);
		}
	}

	[Test]
	public async Task CancelledExportStaysCancelledWhenCollectionsThrew()
	{
		ExportJobRunner runner = new();
		using TempFolder temp = new(nameof(CancelledExportStaysCancelledWhenCollectionsThrew));
		GameData gameData = CreateTextAssetGame();

		ExportJobStatus final = await runner.RunAsync(Path.Combine(temp.FullName, "Export"), (control, staging) =>
		{
			control.ProgressReported += (current, _) =>
			{
				if (current == 3)
				{
					runner.Cancel();
				}
			};
			new FailingExportHandler("Text").Export(gameData, staging, LocalFileSystem.Instance, control);
		}).WaitAsync(Timeout);

		using (Assert.Multiple())
		{
			await Assert.That(final.State).IsEqualTo(ExportJobState.Cancelled);
			await Assert.That(temp.ListEntries()).IsEqualTo("");
		}
	}

	[Test]
	public async Task CommandsPageStaysOpenAndDoesNotCallAnIncompleteExportComplete()
	{
		StringWriter writer = new();
		ExportProgressPanel.Write(writer);
		string html = writer.ToString();
		string script = Encoding.UTF8.GetString(await StaticContentLoader.LoadEmbedded("/js/commands_page.js"));

		int incomplete = html.IndexOf(Localization.ExportIncomplete, StringComparison.Ordinal);
		using (Assert.Multiple())
		{
			await Assert.That(script).Contains("status.state === 'Failed' || status.failed > 0 || status.skipped_count > 0");
			await Assert.That(incomplete).IsGreaterThan(0);
			await Assert.That(incomplete).IsLessThan(html.IndexOf(Localization.ExportComplete, StringComparison.Ordinal))
				.Because("the first condition that holds decides which text is shown");
		}
	}

	private static GameData CreateTextAssetGame()
	{
		ProcessedAssetCollection collection = AssetCreator.CreateCollection(UnityVersion.V_2022);
		for (int i = 0; i < 3; i++)
		{
			AddTextAsset(collection, $"Text{i}");
		}
		return CreateGameData(collection);
	}

	private static void AddTextAsset(ProcessedAssetCollection collection, string name)
	{
		ITextAsset textAsset = collection.CreateTextAsset();
		textAsset.Name = name;
		textAsset.Script_C49 = "content";
	}

	/// <summary>
	/// Adds a navigation mesh whose height mesh is not made of triangles, which its exporter rejects with an exception.
	/// </summary>
	private static void AddBrokenNavMesh(ProcessedAssetCollection collection, string name)
	{
		INavMeshData navMesh = collection.CreateNavMeshData();
		navMesh.Name = name;
		navMesh.HeightMeshes!.AddNew().Indices.Add(0);
	}

	private static GameData CreateGameData(ProcessedAssetCollection collection)
	{
		return new GameData((GameBundle)collection.Bundle, collection.Version, new BaseManager((s) => { }), null);
	}

	private static string ListFiles(string directory, string pattern)
	{
		return string.Join('|', Directory.GetFiles(directory, pattern, SearchOption.AllDirectories).Select(Path.GetFileName).Order(StringComparer.Ordinal));
	}

	/// <summary>
	/// Exports a Unity project in which every text asset whose name starts with <paramref name="prefix"/> throws.
	/// </summary>
	private sealed class FailingExportHandler(string prefix) : ExportHandler(new FullConfiguration())
	{
		protected override void BeforeExport(ProjectExporter projectExporter)
		{
			projectExporter.OverrideExporter<ITextAsset>(new FailingAssetExporter(prefix));
		}
	}

	private sealed class FailingAssetExporter(string prefix) : IAssetExporter
	{
		public bool TryCreateCollection(IUnityObjectBase asset, [NotNullWhen(true)] out IExportCollection? exportCollection)
		{
			exportCollection = asset is ITextAsset textAsset && textAsset.Name.String.StartsWith(prefix, StringComparison.Ordinal)
				? new AssetExportCollection<IUnityObjectBase>(this, asset)
				: null;
			return exportCollection is not null;
		}

		public bool Export(IExportContainer container, IUnityObjectBase asset, string path, FileSystem fileSystem) => throw new InvalidOperationException("Simulated failure.");

		public AssetType ToExportType(IUnityObjectBase asset) => AssetType.Meta;

		public bool ToUnknownExportType(Type type, out AssetType assetType)
		{
			assetType = AssetType.Meta;
			return true;
		}
	}
}
