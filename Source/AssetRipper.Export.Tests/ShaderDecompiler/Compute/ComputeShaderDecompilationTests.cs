using AssetRipper.Assets.Collections;
using AssetRipper.ShaderDecompiler;
using AssetRipper.ShaderDecompiler.Compute;
using AssetRipper.ShaderDecompiler.Hlsl;
using AssetRipper.ShaderDecompiler.Results;
using AssetRipper.ShaderDecompiler.Validation;
using AssetRipper.SourceGenerated.Classes.ClassID_72;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Compute;

/// <summary>
/// Decompiles compute shader assets: kernel and keyword selection, renderers and failures.
/// </summary>
internal class ComputeShaderDecompilationTests
{
	private const string PatternSource = """
		RWTexture2D<float4> _Result;
		float4 _ColorA;
		float4 _ColorB;
		uint _Size;
		[numthreads(8, 8, 1)]
		void CSPattern(uint3 id : SV_DispatchThreadID)
		{
			if (id.x >= _Size || id.y >= _Size)
			{
				return;
			}
		#if defined(CHECKER)
			uint checker = ((id.x >> 4) ^ (id.y >> 4)) & 1u;
		#else
			uint checker = (id.x >> 3) & 1u;
		#endif
			_Result[id.xy] = checker != 0u ? _ColorA : _ColorB;
		}
		""";

	private static readonly (string Name, int Type, int Columns, int Offset)[] PatternGlobals = [("_ColorA", 0, 4, 0), ("_ColorB", 0, 4, 16), ("_Size", 5, 1, 32)];
	private static readonly (string Name, int Register, int Dimension)[] PatternViews = [("_Result", 0, 2)];

	[Test]
	public async Task KeywordVariantsOfAKernelAreSelectedByTheirKeywords()
	{
		byte[] plain = ComputeRoundTrip.Compile(PatternSource, "CSPattern", []);
		byte[] checker = ComputeRoundTrip.Compile(PatternSource, "CSPattern", ["CHECKER"]);
		IComputeShader shader = ComputeTestShaders.Create(CreateCollection(), "Pattern", ComputeRenderer.Direct3D11,
			("CSPattern", [new ComputeTestShaders.Program(plain, [""], PatternGlobals, PatternViews), new ComputeTestShaders.Program(checker, ["CHECKER"], PatternGlobals, PatternViews)], ["CHECKER"]));
		ShaderDecompilerOptions options = new();
		options.KeepOriginalPrograms = true;

		ShaderDecompilationResult result = ComputeShaderDecompilation.Decompile(shader, options);
		List<StageReport> stages = [.. result.Passes[0].Variants.Select(v => v.Stages.Single())];
		ProgramMatch plainMatch = ProgramComparer.Compare(stages[0], ComputeRoundTrip.Compile(result.Text, "CSPattern", ["DECOMPILED_KERNEL_0"]))!;
		ProgramMatch checkerMatch = ProgramComparer.Compare(stages[1], ComputeRoundTrip.Compile(result.Text, "CSPattern", ["DECOMPILED_KERNEL_0", "CHECKER"]))!;

		using (Assert.Multiple())
		{
			await Assert.That(result.Status).IsEqualTo(DecompilationStatus.Ok);
			await Assert.That(result.Platform).IsEqualTo(GPUPlatform.D3D11);
			await Assert.That(result.Text).Contains("#pragma kernel CSPattern DECOMPILED_KERNEL_0");
			await Assert.That(result.Text).Contains("#pragma multi_compile_local __ CHECKER");
			await Assert.That(result.Text).Contains("#if defined(CHECKER)\n#define DECOMPILED_VARIANT 1");
			await Assert.That(result.Text).Contains("RWTexture2D<float4> _Result : register(u0);");
			await Assert.That(result.Text).Contains("uint _Size;");
			await Assert.That(result.Passes[0].Kind).IsEqualTo(ComputeShaderWriter.KernelKind);
			await Assert.That(result.Passes[0].VariantsEmitted).IsEqualTo(2);
			await Assert.That(result.Passes[0].Variants[1].Defines).IsEquivalentTo(["CHECKER", "DECOMPILED_KERNEL_0"]);
			await ComputeRoundTrip.AssertSameProgram(plainMatch, result.Text);
			await ComputeRoundTrip.AssertSameProgram(checkerMatch, result.Text);
		}
	}

	[Test]
	public async Task KernelsAreReadFromTheVariantMapOf2020Assets()
	{
		// From 2020.1 to 2021 every keyword set stores its own copy of the program; equal copies share one branch.
		byte[] plain = ComputeRoundTrip.Compile(PatternSource, "CSPattern", []);
		byte[] checker = ComputeRoundTrip.Compile(PatternSource, "CSPattern", ["CHECKER"]);
		IComputeShader shader = ComputeTestShaders.Create(AssetCreator.CreateCollection(ComputeTestShaders.VariantMapVersion), "Pattern", ComputeRenderer.Direct3D11,
			("CSPattern", [new ComputeTestShaders.Program(plain, ["", "UNUSED"], PatternGlobals, PatternViews), new ComputeTestShaders.Program(checker, ["CHECKER"], PatternGlobals, PatternViews)], []));
		ShaderDecompilerOptions options = new();
		options.KeepOriginalPrograms = true;

		List<ComputeKernelSource> kernels = ComputeShaderReader.ReadKernels(shader.Variants![0]);
		ShaderDecompilationResult result = ComputeShaderDecompilation.Decompile(shader, options);
		ProgramMatch plainMatch = ProgramComparer.Compare(result.Passes[0].Variants[0].Stages.Single(), ComputeRoundTrip.Compile(result.Text, "CSPattern", ["DECOMPILED_KERNEL_0"]))!;
		ProgramMatch checkerMatch = ProgramComparer.Compare(result.Passes[0].Variants[2].Stages.Single(), ComputeRoundTrip.Compile(result.Text, "CSPattern", ["DECOMPILED_KERNEL_0", "CHECKER"]))!;

		using (Assert.Multiple())
		{
			await Assert.That(shader.Variants[0].Has_KernelParents()).IsTrue();
			await Assert.That(shader.Variants[0].KernelParents![0].Has_VariantMap()).IsTrue();
			await Assert.That(shader.Variants[0].KernelParents![0].Has_UniqueVariants()).IsFalse();
			await Assert.That(kernels.Single().Name).IsEqualTo("CSPattern");
			await Assert.That(kernels.Single().Programs.Count).IsEqualTo(2);
			await Assert.That(kernels.Single().Programs[0].KeywordSets.Select(s => string.Join(' ', s.Keywords))).IsEquivalentTo(["", "UNUSED"]);
			await Assert.That(kernels.Single().Programs[0].Parameters.Uavs.Single().Name).IsEqualTo("_Result");
			await Assert.That(result.Status).IsEqualTo(DecompilationStatus.Ok);
			await Assert.That(result.Passes[0].VariantsEmitted).IsEqualTo(3);
			await Assert.That(result.Text).Contains("uint _Size;");
			await ComputeRoundTrip.AssertSameProgram(plainMatch, result.Text);
			await ComputeRoundTrip.AssertSameProgram(checkerMatch, result.Text);
		}
	}

	[Test]
	public async Task KernelsAreReadFromTheKernelListOfPre2020Assets()
	{
		// Before 2020.1 a variant stores one program per kernel and no keywords.
		byte[] plain = ComputeRoundTrip.Compile(PatternSource, "CSPattern", []);
		IComputeShader shader = ComputeTestShaders.Create(AssetCreator.CreateCollection(ComputeTestShaders.KernelListVersion), "Pattern", ComputeRenderer.Direct3D11,
			("CSFirst", [new ComputeTestShaders.Program(plain, [""], PatternGlobals, PatternViews)], []),
			("CSPattern", [new ComputeTestShaders.Program(plain, [""], PatternGlobals, PatternViews)], []));
		ShaderDecompilerOptions options = new();
		options.KeepOriginalPrograms = true;

		List<ComputeKernelSource> kernels = ComputeShaderReader.ReadKernels(shader.Variants![0]);
		ShaderDecompilationResult result = ComputeShaderDecompilation.Decompile(shader, options);
		ProgramMatch match = ProgramComparer.Compare(result.Passes[1].Variants[0].Stages.Single(), ComputeRoundTrip.Compile(result.Text, "CSPattern", ["DECOMPILED_KERNEL_1"]))!;

		using (Assert.Multiple())
		{
			await Assert.That(shader.Variants[0].Has_KernelParents()).IsFalse();
			await Assert.That(kernels.Select(k => k.Name)).IsEquivalentTo(["CSFirst", "CSPattern"]);
			await Assert.That(kernels[1].Programs.Single().Parameters.ConstantBuffers.Single().Name).IsEqualTo("$Globals");
			await Assert.That(result.Status).IsEqualTo(DecompilationStatus.Ok);
			await Assert.That(result.Text).Contains("#pragma kernel CSFirst DECOMPILED_KERNEL_0\n#pragma kernel CSPattern DECOMPILED_KERNEL_1");
			await Assert.That(result.Text).Contains("RWTexture2D<float4> _Result : register(u0);");
			await Assert.That(result.Text).DoesNotContain("multi_compile");
			await ComputeRoundTrip.AssertSameProgram(match, result.Text);
		}
	}

	[Test]
	public async Task KernelsWithoutProgramsKeepTheirIndexWithAnEmptyKernel()
	{
		byte[] plain = ComputeRoundTrip.Compile(PatternSource, "CSPattern", []);
		IComputeShader shader = ComputeTestShaders.Create(CreateCollection(), "Pattern", ComputeRenderer.Direct3D11,
			("CSStripped", [], []),
			("CSPattern", [new ComputeTestShaders.Program(plain, [""], PatternGlobals, PatternViews)], []));

		ShaderDecompilationResult result = ComputeShaderDecompilation.Decompile(shader);

		using (Assert.Multiple())
		{
			await Assert.That(result.Status).IsEqualTo(DecompilationStatus.Ok);
			await Assert.That(result.Text).Contains("#pragma kernel CSStripped DECOMPILED_KERNEL_0\n#pragma kernel CSPattern DECOMPILED_KERNEL_1");
			await Assert.That(result.Passes[0].Status).IsEqualTo(DecompilationStatus.Skipped);
			await Assert.That(result.Passes[1].Status).IsEqualTo(DecompilationStatus.Ok);
			await Assert.That(D3DShaderCompiler.Compile(result.Text, "CSStripped", "cs_5_0", ["DECOMPILED_KERNEL_0"]).Success).IsTrue();
			await Assert.That(D3DShaderCompiler.Compile(result.Text, "CSPattern", "cs_5_0", ["DECOMPILED_KERNEL_1"]).Success).IsTrue();
		}
	}

	[Test]
	public async Task ShaderWithoutVariantsFails()
	{
		IComputeShader shader = CreateCollection().CreateComputeShader();
		shader.Name = "Empty";

		ShaderDecompilationResult result = ComputeShaderDecompilation.Decompile(shader);

		using (Assert.Multiple())
		{
			await Assert.That(result.Status).IsEqualTo(DecompilationStatus.Failed);
			await Assert.That(result.Reasons).Contains("The compute shader has no compiled kernels.");
			await Assert.That(result.Text).IsEmpty();
		}
	}

	[Test]
	public async Task ShaderWithOnlyBrokenVulkanKernelsFailsWithTheKernelsReason()
	{
		IComputeShader shader = ComputeTestShaders.Create(CreateCollection(), "VulkanOnly", ComputeRenderer.Vulkan,
			("CSMain", [new ComputeTestShaders.Program([3, 2, 35, 7], [""], [], [])], []));

		ShaderDecompilationResult result = ComputeShaderDecompilation.Decompile(shader);

		using (Assert.Multiple())
		{
			await Assert.That(result.Status).IsEqualTo(DecompilationStatus.Failed);
			await Assert.That(result.Platform).IsEqualTo(GPUPlatform.Vulkan);
			await Assert.That(result.AvailablePlatforms).IsEquivalentTo([GPUPlatform.Vulkan]);
			await Assert.That(result.Passes.Single().Variants.Single().Stages.Single().Reasons.Single()).Contains("neither SPIR-V nor SMOL-V");
		}
	}

	[Test]
	public async Task ShaderWithoutKernelsOfASupportedRendererFailsWithTheReason()
	{
		IComputeShader shader = ComputeTestShaders.Create(CreateCollection(), "OpenGLES2Only", ComputeRenderer.OpenGLES20,
			("CSMain", [new ComputeTestShaders.Program([1, 2, 3, 4], [""], [], [])], []));

		ShaderDecompilationResult result = ComputeShaderDecompilation.Decompile(shader);

		using (Assert.Multiple())
		{
			await Assert.That(result.Status).IsEqualTo(DecompilationStatus.Failed);
			await Assert.That(result.Text).IsEmpty();
			await Assert.That(result.Reasons.Single()).IsEqualTo("No compute kernel backend reads the programs of this shader's graphics APIs: OpenGL ES 2.");
		}
	}

	[Test]
	public async Task Direct3D12KernelsAreUsedWithoutDirect3D11Ones()
	{
		byte[] plain = ComputeRoundTrip.Compile(PatternSource, "CSPattern", []);
		IComputeShader shader = ComputeTestShaders.Create(CreateCollection(), "Pattern", ComputeRenderer.Direct3D12,
			("CSPattern", [new ComputeTestShaders.Program(plain, [""], PatternGlobals, PatternViews)], []));

		ShaderDecompilationResult result = ComputeShaderDecompilation.Decompile(shader);

		using (Assert.Multiple())
		{
			await Assert.That(result.Status).IsEqualTo(DecompilationStatus.Ok);
			await Assert.That(result.Reasons.Single()).IsEqualTo("Decompiled from the Direct3D 12 kernels, because the shader has no Direct3D 11 kernels.");
			await Assert.That(result.Text).Contains("void CSPattern(uint3 vThreadID : SV_DispatchThreadID)");
		}
	}

	[Test]
	public async Task KernelWithBrokenCodeFailsTheShaderWhenItIsTheOnlyOne()
	{
		IComputeShader shader = ComputeTestShaders.Create(CreateCollection(), "Broken", ComputeRenderer.Direct3D11,
			("CSMain", [new ComputeTestShaders.Program([1, 2, 3, 4, 5, 6, 7, 8], [""], [], [])], []));

		ShaderDecompilationResult result = ComputeShaderDecompilation.Decompile(shader);

		using (Assert.Multiple())
		{
			await Assert.That(result.Status).IsEqualTo(DecompilationStatus.Failed);
			await Assert.That(result.Passes.Single().Variants.Single().Stages.Single().Reasons.Single()).Contains("does not contain a DXBC container");
		}
	}

	[Test]
	[Arguments("", new string[0])]
	[Arguments("A", new[] { "A" })]
	[Arguments("B  A", new[] { "A", "B" })]
	public async Task KeywordSetKeysAreSplitAtSpaces(string key, string[] expected)
	{
		await Assert.That(ComputeShaderReader.ParseKeywords(key).Keywords).IsEquivalentTo(expected);
	}

	[Test]
	[Arguments(0b0011, "GroupMemoryBarrierWithGroupSync")]
	[Arguments(0b0010, "GroupMemoryBarrier")]
	[Arguments(0b0001, "GroupMemoryBarrierWithGroupSync")]
	[Arguments(0b1000, "DeviceMemoryBarrier")]
	[Arguments(0b0100, "DeviceMemoryBarrier")]
	[Arguments(0b1001, "DeviceMemoryBarrierWithGroupSync")]
	[Arguments(0b1010, "AllMemoryBarrier")]
	[Arguments(0b1011, "AllMemoryBarrierWithGroupSync")]
	public async Task SyncFlagsBecomeTheMatchingBarrier(int flags, string expected)
	{
		await Assert.That(UShaderFunctionToHlsl.GetBarrierFunction(flags)).IsEqualTo(expected);
	}

	private static ProcessedAssetCollection CreateCollection()
	{
		return AssetCreator.CreateCollection(ComputeTestShaders.Version);
	}
}
