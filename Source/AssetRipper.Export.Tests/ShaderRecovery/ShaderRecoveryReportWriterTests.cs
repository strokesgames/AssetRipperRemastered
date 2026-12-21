using AssetRipper.Export.Configuration;
using AssetRipper.Export.UnityProjects.Shaders.Decompilation;
using AssetRipper.Primitives;
using AssetRipper.ShaderDecompiler.Results;
using AssetRipper.ShaderDecompiler.ShaderGraph;
using AssetRipper.ShaderDecompiler.ShaderGraph.Surface;
using System.Text.Json;

namespace AssetRipper.Export.Tests.ShaderRecovery;

/// <summary>
/// The JSON report, Markdown summary and log line written by <see cref="ShaderRecoveryReportWriter"/>.
/// </summary>
internal class ShaderRecoveryReportWriterTests
{
	private const string ProjectRoot = "Export\\ExportedProject";

	[Test]
	public async Task JsonListsTotalsPlatformsAndEveryShaderWithItsPasses()
	{
		ShaderRecoveryReport report = CreateReport();

		using JsonDocument json = WriteJson(report);
		JsonElement root = json.RootElement;
		JsonElement totals = root.GetProperty("totals");
		JsonElement lit = root.GetProperty("shaders").EnumerateArray().Single(s => s.GetProperty("name").GetString() == "Custom/Lit");
		JsonElement pass = lit.GetProperty("passDetails")[0];
		JsonElement commonReason = root.GetProperty("commonReasons").EnumerateArray().Single(r => r.GetProperty("reason").GetString() == "Vulkan programs are not decompiled yet.");

		using (Assert.Multiple())
		{
			await Assert.That(commonReason.GetProperty("shaders").GetInt32()).IsEqualTo(1);
			await Assert.That(root.GetProperty("unityVersion").GetString()).IsEqualTo("2022.3.62f1");
			await Assert.That(root.GetProperty("shaderExportMode").GetString()).IsEqualTo("Dummy");
			await Assert.That(totals.GetProperty("shaders").GetInt32()).IsEqualTo(3);
			await Assert.That(totals.GetProperty("decompiled").GetInt32()).IsEqualTo(2);
			await Assert.That(totals.GetProperty("dummyFallback").GetInt32()).IsEqualTo(1);
			await Assert.That(totals.GetProperty("partial").GetInt32()).IsEqualTo(1);
			await Assert.That(totals.GetProperty("variantsEmitted").GetInt32()).IsEqualTo(4);
			await Assert.That(root.GetProperty("platforms")[0].GetProperty("platform").GetString()).IsEqualTo("D3D11");
			await Assert.That(root.GetProperty("platforms")[0].GetProperty("shaders").GetInt32()).IsEqualTo(2);
			await Assert.That(lit.GetProperty("path").GetString()).IsEqualTo("Assets/Shader/Lit.shader");
			await Assert.That(lit.GetProperty("status").GetString()).IsEqualTo("Partial");
			await Assert.That(pass.GetProperty("name").GetString()).IsEqualTo("Forward");
			await Assert.That(pass.GetProperty("variantsFailed").GetInt32()).IsEqualTo(1);
			await Assert.That(pass.GetProperty("reasons")[0].GetProperty("count").GetInt32()).IsEqualTo(1);
		}
	}

	[Test]
	public async Task CommonReasonsAreCountedOncePerShader()
	{
		ShaderRecoveryReport report = CreateReport();
		ShaderRecoveryEntry second = new("Custom/Other", $"{ProjectRoot}\\Assets\\Shader\\Other.shader");
		second.Status = DecompilationStatus.Failed;
		second.AddReason("Vulkan programs are not decompiled yet.");
		second.AddReason("Vulkan programs are not decompiled yet.");
		report.Add(second);

		List<ReasonCount> reasons = ShaderRecoveryReportWriter.GetCommonReasons(report.GetEntries());

		using (Assert.Multiple())
		{
			await Assert.That(reasons[0].Reason).IsEqualTo("Vulkan programs are not decompiled yet.");
			await Assert.That(reasons[0].Count).IsEqualTo(2);
			await Assert.That(second.Reasons.Count).IsEqualTo(1);
		}
	}

	[Test]
	public async Task MarkdownHasTheSummaryAndAnEscapedRowPerShader()
	{
		string markdown = ShaderRecoveryReportWriter.CreateMarkdown(CreateReport(), ProjectRoot);

		using (Assert.Multiple())
		{
			await Assert.That(markdown).StartsWith("# Shader recovery report (beta)");
			await Assert.That(markdown).Contains("| Shaders | 3 |");
			await Assert.That(markdown).Contains("| Dummy shader fallbacks | 1 |");
			await Assert.That(markdown).Contains("| Custom/Pipe\\|Name | Assets/Shader/Pipe.shader | Vulkan |");
			await Assert.That(markdown).Contains("| Custom/Lit | Assets/Shader/Lit.shader | D3D11 | 1 | 2 / 2 | Partial | Decompiled | Fragment: no HLSL for gather4 |");
			await Assert.That(markdown).DoesNotContain("## Shader Graphs").Because("reconstruction is off");
		}
	}

	[Test]
	public async Task SummaryLineCountsTheOutputs()
	{
		await Assert.That(ShaderRecoveryReportWriter.CreateSummaryLine(CreateReport()))
			.IsEqualTo("Shader recovery (beta): 3 shaders, 2 decompiled (1 partial), 0 with nothing to decompile, 1 dummy fallbacks, 0 from source text");
	}

	[Test]
	public async Task ShaderWithNothingToDecompileIsNotCountedAsDecompiled()
	{
		ShaderRecoveryReport report = CreateReport();
		ShaderDecompilationResult empty = DecompiledShaderExporterTests.Result(DecompilationStatus.Ok, "text");
		empty.Passes.Clear();
		ShaderRecoveryEntry stripped = new("Custom/Stripped", $"{ProjectRoot}\\Assets\\Shader\\Stripped.shader");
		stripped.Fill(empty);
		stripped.Status = DecompilationStatus.Skipped;
		stripped.Output = ShaderExportOutput.Decompiled;
		report.Add(stripped);

		using JsonDocument json = WriteJson(report);
		JsonElement totals = json.RootElement.GetProperty("totals");
		JsonElement d3d11 = json.RootElement.GetProperty("platforms").EnumerateArray().Single(p => p.GetProperty("platform").GetString() == "D3D11");
		string markdown = ShaderRecoveryReportWriter.CreateMarkdown(report, ProjectRoot);

		using (Assert.Multiple())
		{
			await Assert.That(totals.GetProperty("decompiled").GetInt32()).IsEqualTo(2);
			await Assert.That(totals.GetProperty("nothingToDecompile").GetInt32()).IsEqualTo(1);
			await Assert.That(d3d11.GetProperty("decompiled").GetInt32()).IsEqualTo(2);
			await Assert.That(d3d11.GetProperty("nothingToDecompile").GetInt32()).IsEqualTo(1);
			await Assert.That(markdown).Contains("| Decompiled | 2 (complete 1, partial 1) |");
			await Assert.That(markdown).Contains("| Nothing to decompile (no passes, written without sub-shaders) | 1 |");
			await Assert.That(markdown).Contains("| D3D11 | 3 | 2 | 1 | 0 |");
			await Assert.That(ShaderRecoveryReportWriter.CreateSummaryLine(report))
				.IsEqualTo("Shader recovery (beta): 4 shaders, 2 decompiled (1 partial), 1 with nothing to decompile, 1 dummy fallbacks, 0 from source text");
		}
	}

	[Test]
	public async Task ShaderGraphRowShowsTheMostImportantReason()
	{
		ShaderRecoveryReport report = new(new UnityVersion(2022, 3, 62, UnityVersionType.Final, 1), ShaderExportMode.Dummy, true, "Universal Lit and Unlit (experimental)");
		ShaderGraphReconstructionReport reconstruction = new("Shader Graphs/Lit");
		reconstruction.Status = ShaderGraphReconstructionStatus.Partial;
		reconstruction.Text = "{}";
		reconstruction.Blocks.Add(new ShaderGraphBlockReport(SurfaceBlockKind.BaseColor, BlockReconstruction.Nodes, "Universal2D pass output"));
		reconstruction.Blocks.Add(new ShaderGraphBlockReport(SurfaceBlockKind.Metallic, BlockReconstruction.NotRecovered, string.Empty));
		ShaderRecoveryEntry entry = new("Shader Graphs/Lit", $"{ProjectRoot}\\Assets\\Shader\\Lit.shader");
		entry.Fill(DecompiledShaderExporterTests.Result(DecompilationStatus.Ok, "text"));
		entry.Output = ShaderExportOutput.Decompiled;
		ShaderGraphRecoveryEntry graph = new();
		graph.Evidence = "ShaderGraphShader tag";
		graph.Outcome = ShaderGraphOutcome.Partial;
		graph.Reasons.AddRange(UniversalShaderGraphReconstructor.Convert(reconstruction).Reasons);
		entry.ShaderGraph = graph;
		report.Add(entry);

		string markdown = ShaderRecoveryReportWriter.CreateMarkdown(report, ProjectRoot);

		await Assert.That(markdown).Contains("| Shader Graphs/Lit | ShaderGraphShader tag | Partial |  | Metallic: NotRecovered |");
	}

	[Test]
	[Arguments("Export\\ExportedProject\\Assets\\Shader\\A.shader", "Export\\ExportedProject", "Assets/Shader/A.shader")]
	[Arguments("/output/ExportedProject/Assets/A.shader", "/output/ExportedProject/", "Assets/A.shader")]
	[Arguments("/elsewhere/A.shader", "/output/ExportedProject", "/elsewhere/A.shader")]
	public async Task PathsAreRelativeToTheProject(string filePath, string projectRoot, string expected)
	{
		await Assert.That(ShaderRecoveryReportWriter.GetProjectPath(filePath, projectRoot)).IsEqualTo(expected);
	}

	private static ShaderRecoveryReport CreateReport()
	{
		ShaderRecoveryReport report = new(new UnityVersion(2022, 3, 62, UnityVersionType.Final, 1), ShaderExportMode.Dummy, false, null);

		ShaderDecompilationResult lit = DecompiledShaderExporterTests.Result(DecompilationStatus.Partial, "text");
		PassReport pass = lit.Passes[0];
		pass.Status = DecompilationStatus.Partial;
		pass.Variants[1].Status = DecompilationStatus.Failed;
		StageReport stage = new("Fragment", "DX11PixelSM50", 1);
		stage.Reasons.Add("no HLSL for gather4");
		pass.Variants[1].Stages.Add(stage);
		ShaderRecoveryEntry litEntry = new("Custom/Lit", $"{ProjectRoot}\\Assets\\Shader\\Lit.shader");
		litEntry.Fill(lit);
		litEntry.Output = ShaderExportOutput.Decompiled;
		report.Add(litEntry);

		ShaderRecoveryEntry unlit = new("Custom/Unlit", $"{ProjectRoot}\\Assets\\Shader\\Unlit.shader");
		unlit.Fill(DecompiledShaderExporterTests.Result(DecompilationStatus.Ok, "text"));
		unlit.Output = ShaderExportOutput.Decompiled;
		report.Add(unlit);

		ShaderRecoveryEntry pipe = new("Custom/Pipe|Name", $"{ProjectRoot}\\Assets\\Shader\\Pipe.shader");
		pipe.Platform = "Vulkan";
		pipe.Status = DecompilationStatus.Failed;
		pipe.Output = ShaderExportOutput.DummyFallback;
		pipe.AddReason("Vulkan programs are not decompiled yet.");
		report.Add(pipe);
		return report;
	}

	private static JsonDocument WriteJson(ShaderRecoveryReport report)
	{
		MemoryStream stream = new();
		ShaderRecoveryReportWriter.WriteJson(stream, report, ProjectRoot);
		return JsonDocument.Parse(stream.ToArray());
	}
}
