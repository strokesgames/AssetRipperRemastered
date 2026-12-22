using AssetRipper.Assets.Bundles;
using AssetRipper.Assets.Collections;
using AssetRipper.Export.Configuration;
using AssetRipper.Export.UnityProjects.ScriptRecovery;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Reports;
using AssetRipper.Import.Configuration;
using AssetRipper.Import.Structure.Assembly.Managers;
using AssetRipper.IO.Files;
using AssetRipper.Primitives;
using AssetRipper.Processing;
using AssetRipper.SourceGenerated.Extensions;
using System.Text.Json;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3;

/// <summary>
/// Checks what the export report says about recovered methods.
/// </summary>
internal class Level3ReportTests
{
	private readonly Level3RecoveryReport report = new();

	[Test]
	public async Task TheReportSaysWhatTheEngineFound()
	{
		report.EngineAvailable = true;
		report.RuntimeOffsets.Add(("ClassStaticFields", "proven, 184"));
		report.RuntimeHelpers.Add(("AllocateObject", 2));
		report.CalleesFound(["SoleOwner", "MethodInfo", "SoleOwner"]);
		report.LimitHit("too many values");
		report.Refused("Unit::Heal", "proof failed: effects differ");
		report.Refused("Unit::Attack", "field store: exception handler");
		report.NotProven("Unit::Tick", "unknown type layout: Overlay");
		report.Sort();

		(string markdown, JsonElement json) = Export();

		using (Assert.Multiple())
		{
			await Assert.That(markdown).Contains("| ClassStaticFields | proven, 184 |");
			await Assert.That(markdown).Contains("| AllocateObject | 2 |");
			await Assert.That(markdown).Contains($"| SoleOwner | 2 |{Environment.NewLine}| MethodInfo | 1 |");
			await Assert.That(markdown).Contains("| too many values | 1 |");
			await Assert.That(markdown).Contains($"- Unit::Attack: field store: exception handler{Environment.NewLine}- Unit::Heal: proof failed: effects differ");
			await Assert.That(markdown).Contains("- Unit::Tick: unknown type layout: Overlay");
			await Assert.That(json.GetProperty("engineAvailable").GetBoolean()).IsTrue();
			await Assert.That(json.TryGetProperty("engineNote", out _)).IsFalse();
			await Assert.That(json.GetProperty("runtimeOffsets").GetProperty("ClassStaticFields").GetString()).IsEqualTo("proven, 184");
			await Assert.That(json.GetProperty("runtimeFunctions").GetProperty("AllocateObject").GetInt32()).IsEqualTo(2);
			await Assert.That(json.GetProperty("calleesByEvidence").GetProperty("SoleOwner").GetInt32()).IsEqualTo(2);
			await Assert.That(json.GetProperty("limitsHit").GetProperty("too many values").GetInt32()).IsEqualTo(1);
			await Assert.That(json.GetProperty("refusedBodiesCount").GetInt32()).IsEqualTo(2);
			await Assert.That(json.GetProperty("refusedBodies")[0].GetProperty("method").GetString()).IsEqualTo("Unit::Attack");
			await Assert.That(json.GetProperty("unprovenBodies")[0].GetProperty("reason").GetString()).IsEqualTo("unknown type layout: Overlay");
		}
	}

	[Test]
	public async Task WithoutAnEngineThereIsOnlyTheNote()
	{
		report.EngineNote = "The binary is for another system.";

		(string markdown, JsonElement json) = Export();

		using (Assert.Multiple())
		{
			await Assert.That(markdown).Contains("The binary is for another system.");
			await Assert.That(markdown).DoesNotContain("IL2CPP runtime");
			await Assert.That(json.GetProperty("engineAvailable").GetBoolean()).IsFalse();
			await Assert.That(json.GetProperty("engineNote").GetString()).IsEqualTo("The binary is for another system.");
		}
	}

	private (string Markdown, JsonElement Json) Export()
	{
		ProcessedAssetCollection collection = AssetCreator.CreateCollection(UnityVersion.Parse("6000.3.12f1"));
		GameData gameData = new((GameBundle)collection.Bundle, collection.Version, new BaseManager(_ => { }), null);
		FullConfiguration settings = new();
		settings.ImportSettings.ScriptContentLevel = ScriptContentLevel.Level3;
		settings.ExportRootPath = "/output";
		ScriptRecoveryContext.Get(gameData, settings).Level3Report = report;
		VirtualFileSystem output = new();

		new ScriptRecoveryReportPostExporter().DoPostExport(gameData, settings, output);

		using JsonDocument json = JsonDocument.Parse(output.File.ReadAllText("/output/AuxiliaryFiles/ScriptRecovery/ScriptRecoveryReport.json"));
		return (output.File.ReadAllText("/output/AuxiliaryFiles/ScriptRecovery/ScriptRecoveryReport.md"), json.RootElement.GetProperty("level3Report").Clone());
	}
}
