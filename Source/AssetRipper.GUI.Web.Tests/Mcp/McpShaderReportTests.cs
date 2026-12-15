using AssetRipper.Export.Configuration;
using AssetRipper.Export.UnityProjects.Shaders.Decompilation;
using AssetRipper.GUI.Web.ExportJobs;
using AssetRipper.GUI.Web.MCP;
using AssetRipper.GUI.Web.MCP.Tools;
using AssetRipper.GUI.Web.Tests.ExportJobs;
using AssetRipper.Import.Configuration;
using AssetRipper.Primitives;
using AssetRipper.Processing.Configuration;
using AssetRipper.ShaderDecompiler.Results;
using AssetRipper.SourceGenerated;
using AssetRipper.SourceGenerated.Classes.ClassID_48;
using AssetRipper.SourceGenerated.Extensions;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using System.Text.Json;

namespace AssetRipper.GUI.Web.Tests.Mcp;

/// <summary>
/// The shader recovery report through <c>shader_report</c> and <c>export_report</c>, and a real export with the setting on.
/// </summary>
[NotInParallel(["Mcp", "GameFileLoader.Settings"])]
internal class McpShaderReportTests
{
	private SerializedSettings saved;

	[Before(Test)]
	public void Prepare()
	{
		FullConfiguration settings = GameFileLoader.Settings;
		saved = new SerializedSettings(settings.ImportSettings with { }, settings.ProcessingSettings with { }, settings.ExportSettings with { });
		McpJobs.Runner = new ExportJobRunner();
		McpJobs.Clear();
	}

	[After(Test)]
	public void Restore()
	{
		FullConfiguration settings = GameFileLoader.Settings;
		settings.ImportSettings = saved.Import;
		settings.ProcessingSettings = saved.Processing;
		settings.ExportSettings = saved.Export;
		McpJobs.Runner = ExportJobRunner.Shared;
		McpJobs.Clear();
		McpGame.TestOverride = null;
	}

	[Test]
	public async Task ReportIsSummarizedAndFiltered()
	{
		using TempFolder temp = new(nameof(ReportIsSummarizedAndFiltered));
		WriteReport(temp.FullName);

		JsonElement all = McpResult.Json(ShaderTools.ShaderReport("path", temp.FullName));
		JsonElement failed = McpResult.Json(ShaderTools.ShaderReport("path", temp.FullName, status: "failed", passes: true));
		JsonElement named = McpResult.Json(ShaderTools.ShaderReport("path", temp.FullName, name: "unlit", output: "Decompiled"));
		JsonElement page = McpResult.Json(ShaderTools.ShaderReport("path", temp.FullName, maxItems: 1));

		using (Assert.Multiple())
		{
			await Assert.That(all.GetProperty("totals").GetProperty("shaders").GetInt32()).IsEqualTo(2);
			await Assert.That(all.GetProperty("totals").GetProperty("dummyFallback").GetInt32()).IsEqualTo(1);
			await Assert.That(all.GetProperty("commonReasons")[0].GetProperty("reason").GetString()).IsEqualTo("Vulkan programs are not decompiled yet.");
			await Assert.That(all.GetProperty("shaders").GetProperty("total").GetInt32()).IsEqualTo(2);
			await Assert.That(failed.GetProperty("shaders").GetProperty("total").GetInt32()).IsEqualTo(1);
			await Assert.That(failed.GetProperty("shaders").GetProperty("items")[0].GetProperty("output").GetString()).IsEqualTo("DummyFallback");
			await Assert.That(failed.GetProperty("shaders").GetProperty("items")[0].GetProperty("reasons")[0].GetString()).IsEqualTo("Vulkan programs are not decompiled yet.");
			await Assert.That(named.GetProperty("shaders").GetProperty("items")[0].GetProperty("name").GetString()).IsEqualTo("Custom/Unlit");
			await Assert.That(named.GetProperty("shaders").GetProperty("items")[0].GetProperty("variants").GetString()).IsEqualTo("1/1");
			await Assert.That(page.GetProperty("shaders").GetProperty("returned").GetInt32()).IsEqualTo(1);
			await Assert.That(page.GetProperty("shaders").GetProperty("nextOffset").GetInt32()).IsEqualTo(1);
		}
	}

	[Test]
	public async Task ExportReportHasTheShaderSummary()
	{
		using TempFolder temp = new(nameof(ExportReportHasTheShaderSummary));
		WriteReport(temp.FullName);
		using TempFolder empty = new($"{nameof(ExportReportHasTheShaderSummary)}_empty");

		JsonElement report = McpResult.Json(ExportTools.ExportReport(path: temp.FullName, sections: "shaders"));
		JsonElement without = McpResult.Json(ExportTools.ExportReport(path: empty.FullName, sections: "shaders"));

		using (Assert.Multiple())
		{
			await Assert.That(report.GetProperty("shaders").GetProperty("present").GetBoolean()).IsTrue();
			await Assert.That(report.GetProperty("shaders").GetProperty("totals").GetProperty("decompiled").GetInt32()).IsEqualTo(1);
			await Assert.That(report.GetProperty("shaders").GetProperty("platforms")[0].GetProperty("platform").GetString()).IsEqualTo("D3D11");
			await Assert.That(without.GetProperty("shaders").GetProperty("present").GetBoolean()).IsFalse();
		}
	}

	[Test]
	public async Task MissingReportAndUnknownFiltersAreReported()
	{
		using TempFolder temp = new(nameof(MissingReportAndUnknownFiltersAreReported));
		CallToolResult missing = ShaderTools.ShaderReport("path", temp.FullName);
		CallToolResult status = ShaderTools.ShaderReport("path", temp.FullName, status: "Broken");
		CallToolResult noExport = ShaderTools.ShaderReport();

		using (Assert.Multiple())
		{
			await Assert.That(McpResult.ErrorCode(missing)).IsEqualTo("NotFound");
			await Assert.That(McpResult.Text(missing)).Contains("EnableShaderDecompilation");
			await Assert.That(McpResult.ErrorCode(status)).IsEqualTo("InvalidArgument");
			await Assert.That(McpResult.ErrorCode(noExport)).IsEqualTo("NotFound");
		}
	}

	[Test]
	public async Task ExportStartWithTheSettingWritesTheReport()
	{
		McpTestGame game = McpTestGame.Create();
		IShader shader = game.Collection.CreateShader();
		shader.Name = "Example";
		shader.ParsedForm!.Name = "Custom/Example";
		McpGame.TestOverride = game.GameData;
		using TempFolder temp = new(nameof(ExportStartWithTheSettingWritesTheReport));
		string destination = Path.Combine(temp.FullName, "Export");

		JsonElement start = McpResult.Json(ExportTools.ExportStart(destination, kind: "project", settings: McpResult.Values(("EnableShaderDecompilation", "true"))));
		string jobId = start.GetProperty("jobId").GetString()!;
		JsonElement finished = McpResult.Json(await JobTools.JobWait(NoProgress.Instance, jobId, timeoutSeconds: 60));
		JsonElement report = McpResult.Json(ShaderTools.ShaderReport());
		JsonElement item = report.GetProperty("shaders").GetProperty("items")[0];

		using (Assert.Multiple())
		{
			await Assert.That(finished.GetProperty("job").GetProperty("state").GetString()).IsEqualTo("Succeeded").Because(finished.GetRawText());
			await Assert.That(report.GetProperty("settings").GetProperty("enableShaderDecompilation").GetBoolean()).IsTrue();
			await Assert.That(item.GetProperty("name").GetString()).IsEqualTo("Custom/Example");
			await Assert.That(item.GetProperty("output").GetString()).IsEqualTo("DummyFallback").Because("the shader has no programs to decompile");
			await Assert.That(File.ReadAllText(Path.Combine(destination, "ExportedProject", "Assets", "Shader", "Example.shader"))).Contains("//DummyShaderTextExporter");
		}
	}

	private static void WriteReport(string exportRoot)
	{
		string projectRoot = Path.Combine(exportRoot, "ExportedProject");
		ShaderRecoveryReport report = new(new UnityVersion(2022, 3, 62), ShaderExportMode.Dummy, false, null);

		ShaderDecompilationResult result = new("Custom/Unlit");
		result.Platform = SourceGenerated.Extensions.Enums.Shader.GPUPlatform.D3D11;
		result.Status = DecompilationStatus.Ok;
		result.Text = "Shader \"Custom/Unlit\" { }";
		PassReport pass = new(0, 0, "Pass", "Unlit");
		pass.VariantsFound = 1;
		pass.VariantsEmitted = 1;
		result.Passes.Add(pass);
		ShaderRecoveryEntry unlit = new("Custom/Unlit", Path.Combine(projectRoot, "Assets", "Shader", "Unlit.shader"));
		unlit.Fill(result);
		unlit.Output = ShaderExportOutput.Decompiled;
		report.Add(unlit);

		ShaderRecoveryEntry vulkan = new("Custom/Water", Path.Combine(projectRoot, "Assets", "Shader", "Water.shader"));
		vulkan.Platform = "Vulkan";
		vulkan.Status = DecompilationStatus.Failed;
		vulkan.Output = ShaderExportOutput.DummyFallback;
		vulkan.AddReason("Vulkan programs are not decompiled yet.");
		report.Add(vulkan);

		string directory = Path.Combine(exportRoot, "AuxiliaryFiles", "ShaderRecovery");
		Directory.CreateDirectory(directory);
		using FileStream stream = File.Create(Path.Combine(directory, "ShaderRecoveryReport.json"));
		ShaderRecoveryReportWriter.WriteJson(stream, report, projectRoot);
	}

	/// <summary>
	/// A progress sink that ignores reports, as the SDK does when the client sent no progress token.
	/// </summary>
	private sealed class NoProgress : IProgress<ProgressNotificationValue>
	{
		public static NoProgress Instance { get; } = new();

		public void Report(ProgressNotificationValue value)
		{
		}
	}
}
