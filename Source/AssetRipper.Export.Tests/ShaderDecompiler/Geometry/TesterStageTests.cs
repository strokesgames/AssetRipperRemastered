using AssetRipper.ShaderDecompiler;
using AssetRipper.ShaderDecompiler.DirectX;
using AssetRipper.ShaderDecompiler.Results;
using AssetRipper.ShaderDecompiler.Validation;
using AssetRipper.SourceGenerated.Classes.ClassID_48;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader.GpuProgramType;
using AssetRipper.Tools.ShaderDecompilerTester;
using System.Text.Json;
using TUnit.Assertions.Enums;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Geometry;

/// <summary>
/// Tests for how the shader decompiler tester handles geometry, hull and domain stages: the program dump option, the
/// compile check and the counts in its reports.
/// </summary>
internal class TesterStageTests
{
	[Test]
	public async Task DumpProgramsOptionIsRead()
	{
		TesterOptions? dumping = TesterOptions.Parse(["Game", "--out", "Output", "--dump-programs"]);
		TesterOptions? plain = TesterOptions.Parse(["Game", "--out", "Output"]);

		using (Assert.Multiple())
		{
			await Assert.That(dumping?.DumpPrograms).IsTrue();
			await Assert.That(dumping?.Inputs).IsEquivalentTo(new[] { "Game" });
			await Assert.That(plain?.DumpPrograms).IsFalse();
		}
	}

	[Test]
	public async Task ReportCountsGeometryHullAndDomainStages()
	{
		ShaderDecompilationResult result = new("Test/Stages");
		PassReport pass = new(0, 0, "Normal", "Pass");
		VariantReport variant = new([]);
		variant.Emitted = true;
		pass.Variants.Add(variant);
		result.Passes.Add(pass);
		ShaderTestResult test = new(result, "collection", 1, "shaders/Test_Stages.shader", 0.1);
		test.Compiles[variant] =
		[
			new CompileResult("vertex", "vs_5_0", true, string.Empty, CreateMatch(true)),
			new CompileResult("fragment", "ps_5_0", true, string.Empty, CreateMatch(true)),
			new CompileResult("hull", "hs_5_0", true, string.Empty, CreateMatch(true)),
			new CompileResult("domain", "ds_5_0", true, string.Empty, CreateMatch(false)),
			new CompileResult("geometry", "gs_5_0", false, "stages.hlsl(1,1): error X3000: syntax error", null),
		];
		string folder = CreateFolder();
		try
		{
			ReportWriter.Write(TesterOptions.Parse(["Game", "--out", folder])!, [test]);
			string summary = File.ReadAllText(Path.Combine(folder, "summary.txt"));
			using JsonDocument report = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(folder, "report.json")));
			JsonElement compile = report.RootElement.GetProperty("summary").GetProperty("compile");
			JsonElement match = report.RootElement.GetProperty("summary").GetProperty("match");
			JsonElement domainMatch = report.RootElement.GetProperty("shaders")[0].GetProperty("passes")[0].GetProperty("variants")[0].GetProperty("compile")[3].GetProperty("match");

			using (Assert.Multiple())
			{
				await Assert.That(summary).Contains("D3DCompile: vertex 1/1 (100.0%), fragment 1/1 (100.0%), hull 1/1 (100.0%), domain 1/1 (100.0%), geometry 0/1 (0.0%), all stages 0/1 (0.0%)");
				await Assert.That(summary).Contains("interface 3/4 (75.0%; vertex 1/1, hull 1/1, domain 0/1, fragment 1/1)");
				await Assert.That(summary).Contains("patch constant 100.0%; stage declarations 75.0%");
				await Assert.That(compile.GetProperty("otherStagesCompiled").GetProperty("geometry").GetInt32()).IsEqualTo(1);
				await Assert.That(compile.GetProperty("otherStagesOk").GetProperty("hull").GetInt32()).IsEqualTo(1);
				await Assert.That(compile.GetProperty("otherStagesOk").TryGetProperty("geometry", out _)).IsFalse();
				await Assert.That(compile.GetProperty("errorCodes").GetProperty("X3000").GetInt32()).IsEqualTo(1);
				await Assert.That(match.GetProperty("stageDeclarationMatches").GetInt32()).IsEqualTo(3);
				await Assert.That(match.GetProperty("patchConstantSignatureMatches").GetInt32()).IsEqualTo(4);
				await Assert.That(domainMatch.GetProperty("stageDeclarations").GetBoolean()).IsFalse();
			}
		}
		finally
		{
			Directory.Delete(folder, true);
		}
	}

	[Test]
	public async Task GeometryStageIsCompiledComparedAndDumped()
	{
		IShader shader = GeometryPassWriterTests.CreateShader(GeometryPassWriterTests.GeometrySource,
		[
			(ShaderType.Vertex, "vert", "vs_5_0", ShaderGpuProgramType55.DX11VertexSM50),
			(ShaderType.Geometry, "geom", "gs_5_0", ShaderGpuProgramType55.DX11GeometrySM50),
			(ShaderType.Fragment, "frag", "ps_5_0", ShaderGpuProgramType55.DX11PixelSM50),
		]);
		ShaderDecompilerOptions options = new();
		options.KeepOriginalPrograms = true;
		ShaderDecompilationResult result = ShaderDecompilation.Decompile(shader, options);
		ShaderTestResult test = new(result, "collection", 1, "shaders/Test_Stages.shader", 0.1);
		string folder = CreateFolder();
		try
		{
			ShaderTestRunner.CompilePasses(test, D3DShaderCompiler.EnableBackwardsCompatibility, folder);
			List<CompileResult> compiles = test.Compiles[result.Passes[0].Variants[0]];
			CompileResult? geometry = compiles.FirstOrDefault(c => c.Stage == "geometry");
			string original = Path.Combine(folder, "Test_Stages_p1_v0_geometry.original.dxbc");
			string recompiled = Path.Combine(folder, "Test_Stages_p1_v0_geometry.recompiled.dxbc");

			using (Assert.Multiple())
			{
				await Assert.That(compiles.Select(c => c.Stage)).IsEquivalentTo(new[] { "vertex", "fragment", "geometry" }, CollectionOrdering.Matching);
				await Assert.That(compiles.All(c => c.Success)).IsTrue().Because(string.Join("\n", compiles.Select(c => c.Messages)));
				await Assert.That(geometry?.Profile).IsEqualTo("gs_5_0");
				await Assert.That(geometry?.Match?.InterfaceMatches).IsTrue();
				await Assert.That(geometry?.Match?.StageDeclarationsMatch).IsTrue();
				await Assert.That(File.Exists(original)).IsTrue();
				await Assert.That(File.Exists(recompiled)).IsTrue();
				await Assert.That(DxbcContainer.Parse(File.ReadAllBytes(recompiled)).Program.ProgramType).IsEqualTo(DxbcProgramType.Geometry);
			}
		}
		finally
		{
			Directory.Delete(folder, true);
		}
	}

	private static ProgramMatch CreateMatch(bool stageDeclarations)
	{
		List<string> mismatches = stageDeclarations ? [] : ["stage declarations: dcl_maxout 3 vs dcl_maxout 4"];
		return new ProgramMatch(true, true, 10, 10, 1.0, 0, 0, true, 0, 0, mismatches, new Dictionary<string, int>(), true, stageDeclarations);
	}

	private static string CreateFolder()
	{
		string folder = Path.Combine(Path.GetTempPath(), "AssetRipperTests", $"TesterStages_{Guid.NewGuid():N}");
		Directory.CreateDirectory(folder);
		return folder;
	}
}
