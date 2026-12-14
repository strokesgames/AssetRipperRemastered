using AssetRipper.Assets.Bundles;
using AssetRipper.Assets.Collections;
using AssetRipper.Export.Configuration;
using AssetRipper.Export.UnityProjects;
using AssetRipper.GUI.Web.ExportJobs;
using AssetRipper.Import.Structure.Assembly.Managers;
using AssetRipper.IO.Files;
using AssetRipper.Primitives;
using AssetRipper.Processing;
using AssetRipper.SourceGenerated.Classes.ClassID_114;
using AssetRipper.SourceGenerated.Classes.ClassID_49;
using AssetRipper.SourceGenerated.Extensions;

namespace AssetRipper.GUI.Web.Tests.ExportJobs;

/// <summary>
/// Runs real exports of a small in-memory game through <see cref="ExportJobRunner"/> into temporary folders on disk.
/// </summary>
internal class ExportJobIntegrationTests
{
	private const int AssetCount = 3;
	private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);

	[Test]
	public async Task FinishedUnityProjectExportReplacesTheDestination()
	{
		ExportJobRunner runner = new();
		using TempFolder temp = new(nameof(FinishedUnityProjectExportReplacesTheDestination));
		string destination = Path.Combine(temp.FullName, "Export");
		Directory.CreateDirectory(destination);
		File.WriteAllText(Path.Combine(destination, "stale.txt"), "stale");
		GameData gameData = CreateMonoBehaviourGame();
		ExportHandler handler = new(new FullConfiguration());

		ExportJobStatus final = await runner.RunAsync(destination, (control, staging) => handler.Export(gameData, staging, LocalFileSystem.Instance, control)).WaitAsync(Timeout);

		using (Assert.Multiple())
		{
			await Assert.That(final.State).IsEqualTo(ExportJobState.Succeeded);
			await Assert.That(final.Current).IsEqualTo(AssetCount);
			await Assert.That(final.Total).IsEqualTo(AssetCount);
			await Assert.That(CountFiles(Path.Combine(destination, "ExportedProject", "Assets", "MonoBehaviour"), "*.asset")).IsEqualTo(AssetCount);
			await Assert.That(File.Exists(Path.Combine(destination, "ExportedProject", "ProjectSettings", "ProjectVersion.txt"))).IsTrue();
			await Assert.That(File.Exists(Path.Combine(destination, "stale.txt"))).IsFalse();
			await Assert.That(temp.ListEntries()).IsEqualTo("Export");
		}
	}

	[Test]
	public async Task CancelledUnityProjectExportLeavesTheDestinationUnchanged()
	{
		ExportJobRunner runner = new();
		using TempFolder temp = new(nameof(CancelledUnityProjectExportLeavesTheDestinationUnchanged));
		string destination = Path.Combine(temp.FullName, "Export");
		Directory.CreateDirectory(Path.Combine(destination, "ExportedProject", "Assets"));
		File.WriteAllText(Path.Combine(destination, "ExportedProject", "Assets", "Previous.asset"), "previous export");
		File.WriteAllBytes(Path.Combine(destination, "notes.bin"), [9, 8, 7]);
		string before = TempFolder.Describe(destination);
		GameData gameData = CreateMonoBehaviourGame();
		ExportHandler handler = new(new FullConfiguration());
		int exportedBeforeCancel = -1;

		ExportJobStatus final = await runner.RunAsync(destination, (control, staging) =>
		{
			control.ProgressReported += (current, total) =>
			{
				if (current == 1)
				{
					exportedBeforeCancel = CountFiles(Path.Combine(staging, "ExportedProject", "Assets", "MonoBehaviour"), "*.asset");
					runner.Cancel();
				}
			};
			handler.Export(gameData, staging, LocalFileSystem.Instance, control);
		}).WaitAsync(Timeout);

		using (Assert.Multiple())
		{
			await Assert.That(exportedBeforeCancel).IsEqualTo(1);
			await Assert.That(final.State).IsEqualTo(ExportJobState.Cancelled);
			await Assert.That(final.Current).IsEqualTo(1);
			await Assert.That(TempFolder.Describe(destination)).IsEqualTo(before);
			await Assert.That(temp.ListEntries()).IsEqualTo("Export");
		}
	}

	[Test]
	public async Task PausedPrimaryContentExportResumesAndFinishes()
	{
		ExportJobRunner runner = new();
		using TempFolder temp = new(nameof(PausedPrimaryContentExportResumesAndFinishes));
		string destination = Path.Combine(temp.FullName, "Export");
		GameData gameData = CreateTextAssetGame();
		FullConfiguration settings = new();
		string? stagingPath = null;

		Task<ExportJobStatus> run = runner.RunAsync(destination, (control, staging) =>
		{
			stagingPath = staging;
			control.ProgressReported += (current, total) =>
			{
				if (current == 1)
				{
					control.Pause();
				}
			};
			PrimaryContentExportJob.Export(gameData, settings, staging, LocalFileSystem.Instance, control);
		});
		await WaitUntil(() => runner.GetStatus().State == ExportJobState.Paused);
		ExportJobStatus paused = runner.GetStatus();
		int filesWhilePaused = CountFiles(stagingPath!, "*");
		runner.Resume();
		ExportJobStatus final = await run.WaitAsync(Timeout);

		using (Assert.Multiple())
		{
			await Assert.That(paused.Phase).IsEqualTo("Exporting primary content");
			await Assert.That(paused.Current).IsEqualTo(1);
			await Assert.That(paused.Total).IsEqualTo(AssetCount);
			await Assert.That(filesWhilePaused).IsEqualTo(1);
			await Assert.That(final.State).IsEqualTo(ExportJobState.Succeeded);
			await Assert.That(CountFiles(destination, "*")).IsEqualTo(AssetCount);
			await Assert.That(settings.ExportRootPath).IsEqualTo(stagingPath!);
			await Assert.That(temp.ListEntries()).IsEqualTo("Export");
		}
	}

	private static GameData CreateMonoBehaviourGame()
	{
		ProcessedAssetCollection collection = AssetCreator.CreateCollection(UnityVersion.V_2022);
		for (int i = 0; i < AssetCount; i++)
		{
			IMonoBehaviour monoBehaviour = collection.CreateMonoBehaviour();
			monoBehaviour.Name = $"Behaviour{i}";
		}
		return CreateGameData(collection);
	}

	private static GameData CreateTextAssetGame()
	{
		ProcessedAssetCollection collection = AssetCreator.CreateCollection(UnityVersion.V_2022);
		for (int i = 0; i < AssetCount; i++)
		{
			ITextAsset textAsset = collection.CreateTextAsset();
			textAsset.Name = $"Text{i}";
		}
		return CreateGameData(collection);
	}

	private static GameData CreateGameData(ProcessedAssetCollection collection)
	{
		return new GameData((GameBundle)collection.Bundle, collection.Version, new BaseManager((s) => { }), null);
	}

	private static int CountFiles(string directory, string pattern)
	{
		return Directory.Exists(directory) ? Directory.GetFiles(directory, pattern, SearchOption.AllDirectories).Length : 0;
	}

	private static async Task WaitUntil(Func<bool> condition)
	{
		DateTime deadline = DateTime.UtcNow + Timeout;
		while (!condition())
		{
			if (DateTime.UtcNow > deadline)
			{
				throw new TimeoutException("The condition was not met in time.");
			}
			await Task.Delay(5);
		}
	}
}
