using AssetRipper.Assets.Bundles;
using AssetRipper.Assets.Collections;
using AssetRipper.Export;
using AssetRipper.Export.Configuration;
using AssetRipper.Export.PrimaryContent;
using AssetRipper.Export.UnityProjects;
using AssetRipper.Import.Structure.Assembly.Managers;
using AssetRipper.IO.Files;
using AssetRipper.Primitives;
using AssetRipper.Processing;
using AssetRipper.SourceGenerated.Classes.ClassID_114;
using AssetRipper.SourceGenerated.Classes.ClassID_49;
using AssetRipper.SourceGenerated.Extensions;

namespace AssetRipper.Export.Tests.ExportControls;

/// <summary>
/// Runs real exports of a small in-memory game with an <see cref="ExportControl"/> attached.
/// </summary>
internal class ControlledExportTests
{
	private const int AssetCount = 3;
	private const string OutputPath = "output";
	private const string AssetsDirectory = "/output/ExportedProject/Assets/MonoBehaviour";
	private const string ProjectVersionPath = "/output/ExportedProject/ProjectSettings/ProjectVersion.txt";
	private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

	[Test]
	public async Task PausedExportKeepsItsProgressAndResumesWhereItStopped()
	{
		GameData gameData = CreateGame();
		VirtualFileSystem fileSystem = new();
		using ExportControl control = new();
		control.ProgressReported += (current, total) =>
		{
			if (current == 1)
			{
				control.Pause();
			}
		};

		Task export = Task.Run(() => new ExportHandler(new()).Export(gameData, OutputPath, fileSystem, control));
		await WaitUntil(() => control.GetSnapshot().IsWaiting);
		ExportControlSnapshot paused = control.GetSnapshot();
		int assetsWhilePaused = CountAssets(fileSystem);
		bool postExportRanWhilePaused = fileSystem.File.Exists(ProjectVersionPath);
		await Task.Delay(100);
		int assetsAfterWaiting = CountAssets(fileSystem);

		control.Resume();
		await export.WaitAsync(Timeout);

		using (Assert.Multiple())
		{
			await Assert.That(paused.State).IsEqualTo(ExportControlState.Paused);
			await Assert.That(paused.Phase).IsEqualTo("Exporting assets");
			await Assert.That(paused.Current).IsEqualTo(1);
			await Assert.That(paused.Total).IsEqualTo(AssetCount);
			await Assert.That(assetsWhilePaused).IsEqualTo(1).Because("the export stops right after the first collection");
			await Assert.That(assetsAfterWaiting).IsEqualTo(1).Because("nothing is exported while paused");
			await Assert.That(postExportRanWhilePaused).IsFalse();
			await Assert.That(CountAssets(fileSystem)).IsEqualTo(AssetCount).Because("the resumed export continues with the remaining collections");
			await Assert.That(fileSystem.File.Exists(ProjectVersionPath)).IsTrue();
		}
	}

	[Test]
	public async Task CancelledExportStopsAfterTheCurrentCollection()
	{
		GameData gameData = CreateGame();
		VirtualFileSystem fileSystem = new();
		using ExportControl control = new();
		control.ProgressReported += (current, total) =>
		{
			if (current == 1)
			{
				control.Cancel();
			}
		};

		await Assert.ThrowsAsync<OperationCanceledException>(() => Task.Run(() => new ExportHandler(new()).Export(gameData, OutputPath, fileSystem, control)));
		using (Assert.Multiple())
		{
			await Assert.That(CountAssets(fileSystem)).IsEqualTo(1);
			await Assert.That(fileSystem.File.Exists(ProjectVersionPath)).IsFalse().Because("post-exporters do not run after a cancel");
		}
	}

	[Test]
	public async Task CancelWhilePausedStopsTheExport()
	{
		GameData gameData = CreateGame();
		VirtualFileSystem fileSystem = new();
		using ExportControl control = new();
		control.ProgressReported += (current, total) =>
		{
			if (current == 2)
			{
				control.Pause();
			}
		};

		Task export = Task.Run(() => new ExportHandler(new()).Export(gameData, OutputPath, fileSystem, control));
		await WaitUntil(() => control.GetSnapshot().IsWaiting);
		control.Cancel();

		await Assert.ThrowsAsync<OperationCanceledException>(() => export.WaitAsync(Timeout));
		using (Assert.Multiple())
		{
			await Assert.That(CountAssets(fileSystem)).IsEqualTo(2);
			await Assert.That(fileSystem.File.Exists(ProjectVersionPath)).IsFalse();
		}
	}

	[Test]
	public async Task CancelBeforePostExportSkipsThePostExporters()
	{
		GameData gameData = CreateGame();
		VirtualFileSystem fileSystem = new();
		using ExportControl control = new();
		control.ProgressReported += (current, total) =>
		{
			if (current == total)
			{
				control.Cancel();
			}
		};

		await Assert.ThrowsAsync<OperationCanceledException>(() => Task.Run(() => new ExportHandler(new()).Export(gameData, OutputPath, fileSystem, control)));
		using (Assert.Multiple())
		{
			await Assert.That(CountAssets(fileSystem)).IsEqualTo(AssetCount);
			await Assert.That(fileSystem.File.Exists(ProjectVersionPath)).IsFalse();
		}
	}

	[Test]
	public async Task UntouchedControlExportsTheSameFilesAsNoControl()
	{
		GameData gameData = CreateGame();
		VirtualFileSystem uncontrolled = new();
		new ExportHandler(new()).Export(gameData, OutputPath, uncontrolled);

		VirtualFileSystem controlled = new();
		using ExportControl control = new();
		new ExportHandler(new()).Export(gameData, OutputPath, controlled, control);
		ExportControlSnapshot snapshot = control.GetSnapshot();

		string[] uncontrolledFiles = GetFiles(uncontrolled);
		string[] controlledFiles = GetFiles(controlled);
		using (Assert.Multiple())
		{
			await Assert.That(controlledFiles.Length).IsGreaterThan(AssetCount);
			await Assert.That(string.Join('\n', controlledFiles)).IsEqualTo(string.Join('\n', uncontrolledFiles));
			foreach (string file in uncontrolledFiles)
			{
				await Assert.That(ReadComparable(controlled, file)).IsEqualTo(ReadComparable(uncontrolled, file)).Because(file);
			}
			await Assert.That(snapshot.Current).IsEqualTo(AssetCount);
			await Assert.That(snapshot.Total).IsEqualTo(AssetCount);
			await Assert.That(snapshot.Phase).StartsWith("Post-export: ");
		}
	}

	[Test]
	public async Task PrimaryContentExportStopsAtTheControlCheckpoint()
	{
		ProcessedAssetCollection collection = AssetCreator.CreateCollection(UnityVersion.V_2022);
		for (int i = 0; i < AssetCount; i++)
		{
			ITextAsset textAsset = collection.CreateTextAsset();
			textAsset.Name = $"Text{i}";
		}
		GameData gameData = CreateGameData(collection);
		FullConfiguration settings = new();
		settings.ExportRootPath = "/output";
		VirtualFileSystem fileSystem = new();
		using ExportControl control = new();
		control.ProgressReported += (current, total) =>
		{
			if (current == 1)
			{
				control.Cancel();
			}
		};

		PrimaryContentExporter exporter = PrimaryContentExporter.CreateDefault(gameData, settings);
		exporter.EventExportProgressUpdated += control.StepFinished;

		await Assert.ThrowsAsync<OperationCanceledException>(() => Task.Run(() => exporter.Export(gameData.GameBundle, settings, fileSystem)));
		await Assert.That(fileSystem.Directory.GetFiles("/output", "*", SearchOption.AllDirectories).Length).IsEqualTo(1);
	}

	[Test]
	public async Task PrimaryContentExporterReportsEveryCollection()
	{
		ProcessedAssetCollection collection = AssetCreator.CreateCollection(UnityVersion.V_2022);
		for (int i = 0; i < AssetCount; i++)
		{
			ITextAsset textAsset = collection.CreateTextAsset();
			textAsset.Name = $"Text{i}";
		}
		GameData gameData = CreateGameData(collection);
		FullConfiguration settings = new();
		settings.ExportRootPath = "/output";
		List<(int Index, int Count)> reports = [];

		PrimaryContentExporter exporter = PrimaryContentExporter.CreateDefault(gameData, settings);
		exporter.EventExportProgressUpdated += (index, count) => reports.Add((index, count));
		exporter.Export(gameData.GameBundle, settings, new VirtualFileSystem());

		await Assert.That(string.Join(' ', reports)).IsEqualTo("(0, 3) (1, 3) (2, 3)");
	}

	private static GameData CreateGame()
	{
		ProcessedAssetCollection collection = AssetCreator.CreateCollection(UnityVersion.V_2022);
		for (int i = 0; i < AssetCount; i++)
		{
			IMonoBehaviour monoBehaviour = collection.CreateMonoBehaviour();
			monoBehaviour.Name = $"Behaviour{i}";
		}
		return CreateGameData(collection);
	}

	private static GameData CreateGameData(ProcessedAssetCollection collection)
	{
		return new GameData((GameBundle)collection.Bundle, collection.Version, new BaseManager((s) => { }), null);
	}

	private static int CountAssets(VirtualFileSystem fileSystem)
	{
		return fileSystem.Directory.Exists(AssetsDirectory)
			? fileSystem.Directory.GetFiles(AssetsDirectory, "*.asset", SearchOption.TopDirectoryOnly).Length
			: 0;
	}

	/// <summary>
	/// Reads a file for comparison. Asset collections get a new random GUID in every export, and the meta files record the
	/// export time in seconds, so meta file GUID and timeCreated lines are left out.
	/// </summary>
	private static string ReadComparable(VirtualFileSystem fileSystem, string file)
	{
		string text = Convert.ToHexString(fileSystem.File.ReadAllBytes(file));
		if (!file.EndsWith(".meta", StringComparison.Ordinal))
		{
			return text;
		}
		return string.Join('\n', fileSystem.File.ReadAllText(file).Split('\n').Where(line => !line.StartsWith("guid:", StringComparison.Ordinal) && !line.StartsWith("timeCreated:", StringComparison.Ordinal)));
	}

	private static string[] GetFiles(VirtualFileSystem fileSystem)
	{
		string[] files = fileSystem.Directory.GetFiles("/output", "*", SearchOption.AllDirectories);
		Array.Sort(files, StringComparer.Ordinal);
		return files;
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
