using AssetRipper.Export.Configuration;
using AssetRipper.GUI.Web.MCP;
using AssetRipper.GUI.Web.MCP.Tools;
using AssetRipper.GUI.Web.Tests.ExportJobs;
using AssetRipper.Import.Configuration;
using System.Text.Json;

namespace AssetRipper.GUI.Web.Tests.Mcp;

internal class RecoveryFindingsTests
{
	[Test]
	public async Task MissingScriptsWithPackagesSuggestPackageRestoration()
	{
		RecoveryEvidence evidence = new(new FullConfiguration());
		evidence.MissingReferences = 93;
		evidence.PackageAssemblies = 5;
		RecoveryFindings.Finding finding = RecoveryFindings.Evaluate(evidence).Single(f => f.Code == "MissingPackageScripts");

		using (Assert.Multiple())
		{
			await Assert.That(finding.Fix!["RestorePackageScriptReferences"] is true).IsTrue();
			await Assert.That(finding.RequiresReload).IsFalse();
			await Assert.That(finding.Count).IsEqualTo(93);
		}
	}

	[Test]
	public async Task MissingScriptsWithPackageRestorationOnAreOnlyReported()
	{
		FullConfiguration settings = new();
		settings.ExportSettings.RestorePackageScriptReferences = true;
		RecoveryEvidence evidence = new(settings);
		evidence.MissingReferences = 2;
		evidence.PackageAssemblies = 5;
		List<RecoveryFindings.Finding> findings = RecoveryFindings.Evaluate(evidence);

		using (Assert.Multiple())
		{
			await Assert.That(findings.Any(f => f.Code == "MissingPackageScripts")).IsFalse();
			await Assert.That(findings.Single(f => f.Code == "MissingScripts").Fix).IsNull();
		}
	}

	[Test]
	public async Task DecompilerErrorsSuggestJustMakeItCompile()
	{
		RecoveryEvidence evidence = new(new FullConfiguration());
		evidence.DecompilerErrors = 4;
		RecoveryFindings.Finding finding = RecoveryFindings.Evaluate(evidence).Single(f => f.Code == "DecompilerErrors");

		using (Assert.Multiple())
		{
			await Assert.That(finding.Fix!["JustMakeItCompile"] is true).IsTrue();
			await Assert.That(finding.RequiresReload).IsTrue();
		}
	}

	[Test]
	public async Task Il2CppBelowLevel3SuggestsLevel3()
	{
		RecoveryEvidence evidence = new(new FullConfiguration());
		evidence.Backend = "IL2Cpp";
		RecoveryFindings.Finding finding = RecoveryFindings.Evaluate(evidence).Single(f => f.Code == "Il2CppStubs");

		await Assert.That(finding.Fix!["ScriptContentLevel"]).IsEqualTo(nameof(ScriptContentLevel.Level3));
	}

	[Test]
	public async Task MissingDependenciesOfAnApkPointToTheObb()
	{
		RecoveryEvidence evidence = new(new FullConfiguration());
		evidence.MissingDependencyWarnings = 53;
		evidence.LoadedApk = true;
		RecoveryFindings.Finding finding = RecoveryFindings.Evaluate(evidence).Single(f => f.Code == "MissingDependencies");

		await Assert.That(finding.Action).Contains("OBB");
	}

	[Test]
	public async Task UnreadableAssetsSuggestExportingThem()
	{
		RecoveryEvidence evidence = new(new FullConfiguration());
		evidence.Unreadable = 3;
		RecoveryFindings.Finding finding = RecoveryFindings.Evaluate(evidence).Single(f => f.Code == "UnreadableAssets");

		await Assert.That(finding.Fix!["ExportUnreadableAssets"] is true).IsTrue();
	}

	[Test]
	public async Task UnreadableAssembliesNameTheMetadataProblemWhenItIsKnown()
	{
		const string Problem = "IL2CPP metadata is encrypted or obfuscated: global-metadata.dat starts with DB 00 00 00 instead of IL2CPP's signature AF 1B B1 FA.";
		RecoveryEvidence evidence = new(new FullConfiguration());
		evidence.Backend = "Unknown";
		evidence.AssemblyManagerFailures = 1;
		evidence.ScriptLoadProblem = Problem;
		RecoveryFindings.Finding finding = RecoveryFindings.Evaluate(evidence).Single(f => f.Code == "AssembliesUnreadable");

		using (Assert.Multiple())
		{
			await Assert.That(finding.Message).Contains(Problem);
			await Assert.That(finding.Message).DoesNotContain("usually");
			await Assert.That(finding.Count).IsEqualTo(1);
			await Assert.That(finding.Action).Contains("IL2CPP metadata");
		}
	}

	[Test]
	public async Task MissingMetadataIsAFindingWithoutAnAssemblyManagerError()
	{
		// Without global-metadata.dat the game is never treated as IL2CPP, so no assembly manager fails.
		RecoveryEvidence evidence = new(new FullConfiguration());
		evidence.Backend = "Unknown";
		evidence.ScriptLoadProblem = "IL2CPP metadata is missing: GameAssembly.dll is present, but 'global-metadata.dat' does not exist.";
		RecoveryFindings.Finding finding = RecoveryFindings.Evaluate(evidence).Single(f => f.Code == "AssembliesUnreadable");

		using (Assert.Multiple())
		{
			await Assert.That(finding.Severity).IsEqualTo("error");
			await Assert.That(finding.Message).Contains("IL2CPP metadata is missing");
			await Assert.That(finding.Count).IsEqualTo(1);
		}
	}

	[Test]
	public async Task UnreadableAssembliesWithoutAKnownCauseKeepTheGeneralMessage()
	{
		RecoveryEvidence evidence = new(new FullConfiguration());
		evidence.Backend = "Unknown";
		evidence.AssemblyManagerFailures = 2;
		RecoveryFindings.Finding finding = RecoveryFindings.Evaluate(evidence).Single(f => f.Code == "AssembliesUnreadable");

		using (Assert.Multiple())
		{
			await Assert.That(finding.Message).Contains("usually means encrypted or modified IL2CPP metadata");
			await Assert.That(finding.Count).IsEqualTo(2);
		}
	}

	[Test]
	public async Task NothingToReportGivesNoFindings()
	{
		await Assert.That(RecoveryFindings.Evaluate(new RecoveryEvidence(new FullConfiguration())).Count).IsEqualTo(0);
	}

	[Test]
	public async Task MissingReferencesAreReadFromTheMarkdownReport()
	{
		string[] lines =
		[
			"## MonoBehaviour script references in the exported project",
			"",
			"### Missing script references",
			"",
			"| Asset | GameObject | GUID | fileID | Script | Reason |",
			"|---|---|---|---|---|---|",
			"| Assets/Scenes/Main.unity | Root/Door | 3378d51f1a641be153430371c1cf8720 | 11500000 | Game.Door (Assembly-CSharp, Decompile) | No script, assembly or package in the project has this GUID. |",
			"| Assets/Prefabs/Crate.prefab | Crate | 00000000000000000000000000000000 | 0 | unknown | The script reference is empty. |",
			"",
			"## Next section",
		];
		List<MissingReference> missing = RecoveryReportFile.ParseMissing(lines);

		using (Assert.Multiple())
		{
			await Assert.That(missing.Count).IsEqualTo(2);
			await Assert.That(missing[0].GameObjectPath).IsEqualTo("Root/Door");
			await Assert.That(missing[0].Guid).IsEqualTo("3378d51f1a641be153430371c1cf8720");
			await Assert.That(missing[1].Reason).IsEqualTo("The script reference is empty.");
		}
	}

	[Test]
	[NotInParallel(["Mcp", "GameFileLoader.Settings"])]
	public async Task ReportOfAnExportFolderIncludesFindingsAndMissingReferences()
	{
		using TempFolder temp = new(nameof(ReportOfAnExportFolderIncludesFindingsAndMissingReferences));
		string directory = Path.Combine(temp.FullName, "AuxiliaryFiles", "ScriptRecovery");
		Directory.CreateDirectory(directory);
		File.WriteAllText(Path.Combine(directory, "ScriptRecoveryReport.json"), """
			{"unityVersion":"2022.3.62f1","references":{"total":3,"GameScript":1,"GameAssembly":0,"PackageScript":0,"BuiltIn":0,"Missing":2,"tmp":0},
			 "packages":[{"name":"com.unity.timeline","version":"1.7.6","restored":true,"scripts":4,"mapped":4,"unresolved":0,"reason":"ok","candidates":[{"version":"1.7.6"}]}],
			 "decompilerErrorCount":0,"decompilerErrors":[]}
			""");
		File.WriteAllLines(Path.Combine(directory, "ScriptRecoveryReport.md"),
		[
			"### Missing script references",
			"",
			"| Asset | GameObject | GUID | fileID | Script | Reason |",
			"|---|---|---|---|---|---|",
			"| Assets/A.unity | A | 11111111111111111111111111111111 | 11500000 | unknown | No script, assembly or package in the project has this GUID. |",
			"| Assets/B.unity | B | 22222222222222222222222222222222 | 11500000 | unknown | No script, assembly or package in the project has this GUID. |",
		]);
		using McpGameScope scope = new(null);
		JsonElement report = McpResult.Json(RecoveryTools.RecoveryReport(source: "path", path: temp.FullName, include: "findings,references,missing,packages"));

		using (Assert.Multiple())
		{
			await Assert.That(report.GetProperty("references").GetProperty("Missing").GetInt32()).IsEqualTo(2);
			await Assert.That(report.GetProperty("missing").GetProperty("total").GetInt32()).IsEqualTo(2);
			await Assert.That(report.GetProperty("missing").GetProperty("items")[1].GetProperty("gameObject").GetString()).IsEqualTo("B");
			await Assert.That(report.GetProperty("packages")[0].GetProperty("name").GetString()).IsEqualTo("com.unity.timeline");
			await Assert.That(report.GetProperty("packages")[0].TryGetProperty("candidates", out _)).IsFalse();
			await Assert.That(report.GetProperty("findings").EnumerateArray().Any(f => f.GetProperty("code").GetString() == "MissingScripts")).IsTrue();
		}
	}

	[Test]
	[NotInParallel(["Mcp", "GameFileLoader.Settings"])]
	public async Task MissingTotalComesFromTheJsonReportWhenTheTableIsCut()
	{
		using TempFolder temp = new(nameof(MissingTotalComesFromTheJsonReportWhenTheTableIsCut));
		string directory = Path.Combine(temp.FullName, "AuxiliaryFiles", "ScriptRecovery");
		Directory.CreateDirectory(directory);
		File.WriteAllText(Path.Combine(directory, "ScriptRecoveryReport.json"), """
			{"references":{"total":700,"GameScript":100,"GameAssembly":0,"PackageScript":0,"BuiltIn":0,"Missing":600,"tmp":0},"packages":[],"decompilerErrorCount":0,"decompilerErrors":[]}
			""");
		File.WriteAllLines(Path.Combine(directory, "ScriptRecoveryReport.md"),
		[
			"### Missing script references",
			"",
			"| Asset | GameObject | GUID | fileID | Script | Reason |",
			"|---|---|---|---|---|---|",
			"| Assets/A.unity | A | 11111111111111111111111111111111 | 11500000 | unknown | No script, assembly or package in the project has this GUID. |",
			"| ... 599 more | | | | | |",
		]);
		using McpGameScope scope = new(null);
		JsonElement missing = McpResult.Json(RecoveryTools.RecoveryReport(source: "path", path: temp.FullName, include: "missing")).GetProperty("missing");

		using (Assert.Multiple())
		{
			await Assert.That(missing.GetProperty("total").GetInt32()).IsEqualTo(600);
			await Assert.That(missing.GetProperty("listed").GetInt32()).IsEqualTo(1);
			await Assert.That(missing.GetProperty("items").GetArrayLength()).IsEqualTo(1);
		}
	}

	[Test]
	public async Task FolderWithoutAReportIsNotFound()
	{
		using TempFolder temp = new(nameof(FolderWithoutAReportIsNotFound));

		await Assert.That(McpResult.ErrorCode(RecoveryTools.RecoveryReport(source: "path", path: temp.FullName))).IsEqualTo("NotFound");
	}
}
