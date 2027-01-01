using AssetRipper.Assets.Bundles;
using AssetRipper.Assets.Collections;
using AssetRipper.Export.Configuration;
using AssetRipper.Export.UnityProjects;
using AssetRipper.GUI.Web.ExportJobs;
using AssetRipper.GUI.Web.Tests.ExportJobs;
using AssetRipper.Import.Skipping;
using AssetRipper.Import.Structure.Assembly.Managers;
using AssetRipper.IO.Files;
using AssetRipper.Primitives;
using AssetRipper.Processing;
using AssetRipper.SourceGenerated.Classes.ClassID_49;
using AssetRipper.SourceGenerated.Extensions;
using System.Text.Json;

namespace AssetRipper.GUI.Web.Tests;

/// <summary>
/// The pages and the export status tell what was left out.
/// </summary>
internal class SkippedItemListTests
{
	private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);
	private static readonly SkipStep Reading = new("could not be read", "It is not exported.");

	[Test]
	public async Task CompletelyLoadedGameHasNoList()
	{
		await Assert.That(WriteForLoading(new GameBundle())).IsEqualTo("");
	}

	[Test]
	public async Task LeftOutAssetIsListedWithItsFileAndReason()
	{
		GameBundle gameBundle = new();
		SkipReport.ForLoading(gameBundle).Add(new SkippedItem("Mesh 'Tree' (path ID 5)", "level0", Reading, "The data is too short."));

		string html = WriteForLoading(gameBundle);

		await Assert.That(html).Contains("<li>Mesh &#39;Tree&#39; (path ID 5) in &#39;level0&#39; could not be read: The data is too short. It is not exported.</li>");
	}

	/// <summary>
	/// The commands page is a Vue template, so a name with double braces would run as a script without v-pre.
	/// </summary>
	[Test]
	public async Task NameFromTheGameIsNeitherHtmlNorAScript()
	{
		GameBundle gameBundle = new();
		SkipReport.ForLoading(gameBundle).Add(new SkippedItem("<img src=x> {{ alert(1) }}", null, Reading, null));

		string html = WriteForLoading(gameBundle);

		using (Assert.Multiple())
		{
			await Assert.That(html).DoesNotContain("<img");
			await Assert.That(html[..html.IndexOf('>')]).Contains(" v-pre");
		}
	}

	[Test]
	public async Task LongListIsCutAndStatesTheRest()
	{
		GameBundle gameBundle = new();
		SkipReport report = SkipReport.ForLoading(gameBundle);
		for (int i = 0; i < SkippedItemList.Limit + 5; i++)
		{
			report.Add(new SkippedItem($"Asset{i}", null, Reading, null));
		}

		string html = WriteForLoading(gameBundle);

		using (Assert.Multiple())
		{
			await Assert.That(html).Contains($"{SkippedItemList.Limit + 5}");
			await Assert.That(html).Contains("Asset19 could");
			await Assert.That(html).DoesNotContain("Asset20 could");
			await Assert.That(html).Contains("<li>5 more");
		}
	}

	/// <summary>
	/// No collection failed, but a file is missing, so the export must not look complete.
	/// </summary>
	[Test]
	public async Task ExportThatLeftSomethingOutSaysSoInItsStatus()
	{
		ExportJobRunner runner = new();
		using TempFolder temp = new(nameof(ExportThatLeftSomethingOutSaysSoInItsStatus));
		string destination = Path.Combine(temp.FullName, "Export");
		GameData gameData = CreateGame();

		ExportJobStatus final = await runner.RunAsync(destination, (control, staging) => new BrokenPostExportHandler().Export(gameData, staging, LocalFileSystem.Instance, control)).WaitAsync(Timeout);

		JsonElement json = JsonSerializer.SerializeToElement(final, AppJsonSerializerContext.Default.ExportJobStatus);
		using (Assert.Multiple())
		{
			await Assert.That(final.State).IsEqualTo(ExportJobState.Succeeded);
			await Assert.That(final.Failed).IsEqualTo(0);
			await Assert.That(final.SkippedCount).IsEqualTo(1);
			await Assert.That(final.Message).IsEqualTo($"The export finished in '{destination}'. 1 thing was left out or changed; see the log for the errors.");
			await Assert.That(json.GetProperty("skipped_count").GetInt32()).IsEqualTo(1);
			await Assert.That(json.GetProperty("skipped")[0].GetString()).Contains("Simulated failure.");
		}
	}

	[Test]
	public async Task CompleteExportHasNoList()
	{
		ExportJobRunner runner = new();
		using TempFolder temp = new(nameof(CompleteExportHasNoList));
		GameData gameData = CreateGame();

		ExportJobStatus final = await runner.RunAsync(Path.Combine(temp.FullName, "Export"), (control, staging) => new ExportHandler(new FullConfiguration()).Export(gameData, staging, LocalFileSystem.Instance, control)).WaitAsync(Timeout);

		using (Assert.Multiple())
		{
			await Assert.That(final.State).IsEqualTo(ExportJobState.Succeeded);
			await Assert.That(final.SkippedCount).IsEqualTo(0);
			await Assert.That(final.Skipped).IsNull();
			await Assert.That(final.Message).DoesNotContain("incomplete");
		}
	}

	private static string WriteForLoading(GameBundle gameBundle)
	{
		using StringWriter writer = new();
		SkippedItemList.WriteForLoading(writer, gameBundle);
		return writer.ToString();
	}

	private static GameData CreateGame()
	{
		ProcessedAssetCollection collection = AssetCreator.CreateCollection(UnityVersion.V_2022);
		ITextAsset textAsset = collection.CreateTextAsset();
		textAsset.Name = "Text";
		textAsset.Script_C49 = "content";
		return new GameData((GameBundle)collection.Bundle, collection.Version, new BaseManager(_ => { }), null);
	}

	private sealed class BrokenPostExportHandler() : ExportHandler(new FullConfiguration())
	{
		protected override IEnumerable<IPostExporter> GetPostExporters() => [new BrokenPostExporter()];
	}

	private sealed class BrokenPostExporter : IPostExporter
	{
		public void DoPostExport(GameData gameData, FullConfiguration settings, FileSystem fileSystem)
		{
			throw new InvalidOperationException("Simulated failure.");
		}
	}
}
