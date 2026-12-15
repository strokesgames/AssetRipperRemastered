using AssetRipper.ShaderDecompiler;
using AssetRipper.ShaderDecompiler.Compute;
using AssetRipper.ShaderDecompiler.Validation;
using AssetRipper.SourceGenerated.Classes.ClassID_72;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.Tools.ShaderDecompilerTester;
using System.Text.Json;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Compute;

/// <summary>
/// Tests for the tester's <c>--compute</c> mode: its option, the kernel compile check and the compute counts of the reports.
/// </summary>
internal class ComputeShaderTesterTests
{
	private const string Source = """
		RWTexture2D<float4> _Result;
		float4 _Color;
		[numthreads(8, 8, 1)]
		void CSPattern(uint3 id : SV_DispatchThreadID)
		{
			_Result[id.xy] = _Color * (float)(id.x & 1u);
		}
		""";

	[Test]
	public async Task ComputeOptionSelectsComputeShaders()
	{
		TesterOptions? compute = TesterOptions.Parse(["Game", "--out", "Output", "--compute"]);
		TesterOptions? shaders = TesterOptions.Parse(["Game", "--out", "Output"]);

		using (Assert.Multiple())
		{
			await Assert.That(compute).IsNotNull();
			await Assert.That(compute!.Compute).IsTrue();
			await Assert.That(compute.Inputs).IsEquivalentTo(["Game"]);
			await Assert.That(shaders).IsNotNull();
			await Assert.That(shaders!.Compute).IsFalse();
		}
	}

	[Test]
	public async Task KernelVariantsAreCompiledComparedAndCountedInTheReports()
	{
		byte[] code = ComputeRoundTrip.Compile(Source, "CSPattern", []);
		IComputeShader shader = ComputeTestShaders.Create(AssetCreator.CreateCollection(ComputeTestShaders.Version), "Pattern", ComputeRenderer.Direct3D11,
			("CSPattern", [new ComputeTestShaders.Program(code, [""], [("_Color", 0, 4, 0)], [("_Result", 0, 2)])], []));
		ShaderDecompilerOptions decompilerOptions = new();
		decompilerOptions.KeepOriginalPrograms = true;
		string output = Path.Combine(Path.GetTempPath(), "AssetRipperTests", $"{nameof(ComputeShaderTesterTests)}_{Guid.NewGuid():N}");
		Directory.CreateDirectory(output);
		try
		{
			ShaderTestResult result = ComputeShaderTestRunner.Test(shader, "shaders/Pattern.compute", decompilerOptions, true, D3DShaderCompiler.EnableBackwardsCompatibility);
			CompileResult compile = result.Compiles.Values.Single().Single();
			TesterOptions options = new();
			options.Inputs.Add("Game");
			options.Output = output;
			options.Compute = true;
			ReportWriter.Write(options, [result]);
			string summary = File.ReadAllText(Path.Combine(output, "summary.txt"));
			using JsonDocument json = JsonDocument.Parse(File.ReadAllText(Path.Combine(output, "report.json")));
			JsonElement counts = json.RootElement.GetProperty("summary").GetProperty("compile");

			using (Assert.Multiple())
			{
				await Assert.That(compile.Stage).IsEqualTo(ComputeShaderTestRunner.StageName);
				await Assert.That(compile.Profile).IsEqualTo("cs_5_0");
				await Assert.That(compile.Success).IsTrue().Because(compile.Messages);
				await Assert.That(compile.Match).IsNotNull();
				await Assert.That(compile.Match!.InterfaceMatches).IsTrue();
				await Assert.That(summary).Contains("D3DCompile kernels: 1/1 (100.0%)");
				await Assert.That(summary).Contains("compute 1/1)");
				await Assert.That(counts.GetProperty("computeCompiled").GetInt32()).IsEqualTo(1);
				await Assert.That(counts.GetProperty("computeOk").GetInt32()).IsEqualTo(1);
				await Assert.That(counts.GetProperty("fragmentCompiled").GetInt32()).IsEqualTo(0);
			}
		}
		finally
		{
			Directory.Delete(output, true);
		}
	}
}
