using AssetRipper.Export.Tests.ShaderDecompiler.Dxil;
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

	[Test]
	public async Task ReferenceOptionNamesTheDirect3DBuild()
	{
		TesterOptions? options = TesterOptions.Parse(["Game.apk", "--out", "Output", "--compute", "--reference", "Windows"]);

		using (Assert.Multiple())
		{
			await Assert.That(options).IsNotNull();
			await Assert.That(options!.Reference).IsEqualTo("Windows");
			await Assert.That(options.Inputs).IsEquivalentTo(["Game.apk"]);
		}
	}

	private const string ReferenceSource = """
		RWStructuredBuffer<uint> _Out;
		[numthreads(4, 1, 1)]
		void CSMain(uint3 id : SV_DispatchThreadID)
		{
			_Out[id.x] = id.x;
		}
		""";

	[Test]
	public async Task KernelsOfOtherGraphicsApisAreComparedWithTheReferenceBuild()
	{
		byte[] direct3D = ComputeRoundTrip.Compile(ReferenceSource, "CSMain", []);
		IComputeShader windows = ComputeTestShaders.Create(AssetCreator.CreateCollection(ComputeTestShaders.Version), "Ids", ComputeRenderer.Direct3D11,
			("CSMain", [new ComputeTestShaders.Program(direct3D, [""], [], [("_Out", 0, -1)])], []));
		IComputeShader android = CreateVulkanReferenceShader();
		Dictionary<string, AssetRipper.ShaderDecompiler.Results.StageReport> reference = new(StringComparer.Ordinal);
		ComputeShaderTestRunner.AddReferenceStages(reference, windows);
		ShaderDecompilerOptions decompilerOptions = new();
		decompilerOptions.KeepOriginalPrograms = true;

		ShaderTestResult withReference = ComputeShaderTestRunner.Test(android, "shaders/Ids.compute", decompilerOptions, true, D3DShaderCompiler.EnableBackwardsCompatibility, reference);
		ShaderTestResult without = ComputeShaderTestRunner.Test(android, "shaders/Ids.compute", decompilerOptions, true, D3DShaderCompiler.EnableBackwardsCompatibility);
		CompileResult compared = withReference.Compiles.Values.Single().Single();

		using (Assert.Multiple())
		{
			await Assert.That(reference.Keys).IsEquivalentTo([ComputeShaderTestRunner.GetReferenceKey("Ids", 0, "CSMain", [])]);
			await Assert.That(compared.Success).IsTrue().Because(compared.Messages);
			await Assert.That(compared.Match).IsNotNull();
			await Assert.That(compared.Match!.InterfaceMatches).IsTrue().Because(string.Join("; ", compared.Match.Mismatches));
			await Assert.That(compared.Match.OpcodeSimilarity).IsEqualTo(1.0);
			await Assert.That(without.Compiles.Values.Single().Single().Match).IsNull();
		}
	}

	[Test]
	public async Task WithDxcKernelsOfOtherGraphicsApisWhoseReferenceIsDxilAreCompiledWithDxc()
	{
		Skip.Unless(DxcShaderCompiler.IsAvailable, DxcShaderCompiler.Requirement);
		Skip.Unless(D3DShaderCompiler.IsAvailable, ShaderRoundTrip.Requirement);
		byte[] dxil = DxilRoundTrip.CompileDxil(ReferenceSource, "CSMain", "cs_6_0");
		IComputeShader windows = ComputeTestShaders.Create(AssetCreator.CreateCollection(ComputeTestShaders.Version), "Ids", ComputeRenderer.Direct3D11,
			("CSMain", [new ComputeTestShaders.Program(dxil, [""], [], [("_Out", 0, -1)])], []));
		IComputeShader android = CreateVulkanReferenceShader();
		Dictionary<string, AssetRipper.ShaderDecompiler.Results.StageReport> reference = new(StringComparer.Ordinal);
		ComputeShaderTestRunner.AddReferenceStages(reference, windows);
		ShaderDecompilerOptions decompilerOptions = new();
		decompilerOptions.KeepOriginalPrograms = true;

		ShaderTestResult withDxc = ComputeShaderTestRunner.Test(android, "shaders/Ids.compute", decompilerOptions, true, D3DShaderCompiler.EnableBackwardsCompatibility, reference, true);
		ShaderTestResult withFxc = ComputeShaderTestRunner.Test(android, "shaders/Ids.compute", decompilerOptions, true, D3DShaderCompiler.EnableBackwardsCompatibility, reference);
		CompileResult dxc = withDxc.Compiles.Values.Single().Single();
		CompileResult fxc = withFxc.Compiles.Values.Single().Single();

		using (Assert.Multiple())
		{
			await Assert.That(dxc.Compiler).IsEqualTo(DxcStageCompiler.CompilerName);
			await Assert.That(dxc.Profile).IsEqualTo("cs_6_0");
			await Assert.That(dxc.Success).IsTrue().Because(dxc.Messages);
			await Assert.That(dxc.Match).IsNotNull();
			await Assert.That(dxc.Match!.InterfaceMatches).IsTrue().Because(string.Join("; ", dxc.Match.Mismatches));
			await Assert.That(fxc.Compiler).IsEqualTo("FXC");
			await Assert.That(fxc.Success).IsTrue().Because(fxc.Messages);
			await Assert.That(fxc.Match).IsNull().Because("a DXBC program is not compared with a DXIL reference");
		}
	}

	/// <summary>
	/// A Vulkan compute shader whose kernel writes its thread ID to <c>_Out</c>, as <see cref="ReferenceSource"/> does.
	/// </summary>
	private static IComputeShader CreateVulkanReferenceShader()
	{
		VulkanComputeKernels kernel = new();
		uint output = kernel.StorageBuffer("_Out_origX0X", 0, 1, true);
		uint function = kernel.Begin();
		uint id = kernel.LoadThreadIdX();
		kernel.Builder.Store(kernel.Word(output, id, 0), id);
		ComputeTestShaders.Program vulkanProgram = new(kernel.End(function, 4, 1, 1), [""], [], [("_Out", VulkanComputeKernels.ViewBinding(0), -1)], ThreadGroupSize: [4, 1, 1]);
		return ComputeTestShaders.Create(AssetCreator.CreateCollection(ComputeTestShaders.Version), "Ids", ComputeRenderer.Vulkan, ("CSMain", [vulkanProgram], []));
	}
}
