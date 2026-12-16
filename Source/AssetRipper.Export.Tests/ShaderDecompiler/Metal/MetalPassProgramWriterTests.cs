using AssetRipper.IO.Files;
using AssetRipper.ShaderDecompiler;
using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.ShaderDecompiler.Metal;
using AssetRipper.ShaderDecompiler.Results;
using AssetRipper.ShaderDecompiler.ShaderLab;
using AssetRipper.ShaderDecompiler.Validation;
using AssetRipper.SourceGenerated.Classes.ClassID_48;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader;
using AssetRipper.SourceGenerated.Subclasses.SerializedShader;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Metal;

/// <summary>
/// Tests for decompiling the Metal programs of a whole pass, from the platform blob to the HLSL program and its report.
/// </summary>
internal class MetalPassProgramWriterTests
{
	private const string NormalMapParameters = """
		sampler sampler_BumpMap [[ sampler (0) ]],
		    sampler sampler_MainTex [[ sampler (1) ]],
		    texture2d<half, access::sample > _BumpMap [[ texture(0) ]] ,
		    texture2d<float, access::sample > _MainTex [[ texture(1) ]] ,
		""";

	private const string NormalMapBody = """
		    half4 u_xlat16_0;
		    float4 u_xlat1;
		    u_xlat16_0 = _BumpMap.sample(sampler_BumpMap, input.TEXCOORD0.xy);
		    u_xlat1 = _MainTex.sample(sampler_MainTex, input.TEXCOORD0.xy);
		    output.SV_Target0 = float4(fma(float3(u_xlat16_0.xyz), float3(2.0, 2.0, 2.0), float3(-1.0, -1.0, -1.0)), 1.0) * u_xlat1;
		""";

	[Test]
	public async Task CombiningFailureFailsEveryVariantOfTheBranchWithStubs()
	{
		string fragment = MetalTestShaders.Fragment(string.Empty, "    output.SV_Target0 = float4(input.TEXCOORD0.xy, 0.0, 1.0);");
		// A hull program with a keyword adds a variant whose vertex and fragment programs are those of the first variant, so both
		// variants share one branch.
		IShader shader = MetalTestShaders.CreateShader(BuildTarget.iOS,
		[
			(ShaderType.Vertex, MetalTestShaders.PassThroughVertex, []),
			(ShaderType.Fragment, fragment, []),
			(ShaderType.Hull, MetalTestShaders.PassThroughVertex, ["_TESSELLATION"]),
		]);
		ISerializedShader parsedForm = shader.ParsedForm!;
		MetalPassProgramWriter writer = new(parsedForm, parsedForm.SubShaders[0].Passes[0], ShaderPlatformBlob.Decompress(shader, 0), MetalTestShaders.Unity2022, BuildTarget.iOS, new ShaderDecompilerOptions());
		writer.CreateWriter = static (_, _, _, _) => throw new InvalidOperationException("Unexpected declaration shape.");
		PassReport pass = new(0, 0, "Pass", string.Empty);

		writer.Write(new IndentedTextBuilder(), pass);

		using (Assert.Multiple())
		{
			await Assert.That(pass.HlslProgram.Split("#if DECOMPILED_VARIANT == ").Length).IsEqualTo(2);
			await Assert.That(pass.Variants.Count(v => v.Emitted)).IsEqualTo(2);
			await Assert.That(pass.Status).IsEqualTo(DecompilationStatus.Failed);
			await Assert.That(pass.HlslProgram).Contains("// ERROR: Writing HLSL failed: InvalidOperationException: Unexpected declaration shape.");
			await Assert.That(pass.HlslProgram).Contains("float4 vert() : SV_POSITION");
			await Assert.That(pass.HlslProgram).Contains("float4 frag() : SV_Target");
			foreach (VariantReport variant in pass.Variants)
			{
				await Assert.That(variant.Status).IsEqualTo(DecompilationStatus.Failed).Because(string.Join(" ", variant.Keywords));
				await Assert.That(variant.Stages.Select(s => s.Status)).IsEquivalentTo([DecompilationStatus.Failed, DecompilationStatus.Failed]);
				await Assert.That(variant.Reasons).Contains("Writing HLSL failed: InvalidOperationException: Unexpected declaration shape.");
			}
			if (D3DShaderCompiler.IsAvailable)
			{
				foreach (VariantReport variant in pass.Variants)
				{
					foreach (StageReport stage in variant.Stages)
					{
						D3DCompileResult compiled = D3DShaderCompiler.Compile(pass.HlslProgram, stage.EntryPoint, stage.Profile, variant.Defines);
						await Assert.That(compiled.Success).IsTrue().Because($"{string.Join(" ", variant.Keywords)} {stage.Stage}: {compiled.Messages}");
					}
				}
			}
		}
	}

	[Test]
	[Arguments(BuildTarget.iOS)]
	[Arguments(BuildTarget.tvOS)]
	[Arguments(BuildTarget.VisionOS)]
	public async Task NormalMapSamplesOfMobileBuildsAreConverted(BuildTarget buildTarget)
	{
		PassReport pass = DecompileNormalMapShader(buildTarget);

		using (Assert.Multiple())
		{
			await Assert.That(pass.Status).IsEqualTo(DecompilationStatus.Ok);
			await Assert.That(pass.HlslProgram).Contains("u_xlat16_0 = hlsl_normalMapForMobile(_BumpMap.Sample(sampler_BumpMap, input.TEXCOORD0.xy));");
			await Assert.That(pass.HlslProgram).Contains("baseColor = _MainTex.Sample(sampler_MainTex, input.TEXCOORD0.xy);");
			await Assert.That(pass.HlslProgram).Contains("float4 hlsl_normalMapForMobile(float4 packed)");
			await AssertCompiles(pass);
		}
	}

	[Test]
	public async Task NormalMapSamplesOfMacBuildsStayAsTheyAre()
	{
		// macOS programs read normal maps as Direct3D stores them, so the samples need no conversion.
		PassReport pass = DecompileNormalMapShader(BuildTarget.StandaloneOSXUniversal);

		using (Assert.Multiple())
		{
			await Assert.That(pass.Status).IsEqualTo(DecompilationStatus.Ok);
			await Assert.That(pass.HlslProgram).Contains("bumpMapSample = _BumpMap.Sample(sampler_BumpMap, input.TEXCOORD0.xy);");
			await Assert.That(pass.HlslProgram).DoesNotContain("hlsl_normalMapForMobile");
			await AssertCompiles(pass);
		}
	}

	[Test]
	public async Task UnknownFunctionConstantsMakeTheStagePartial()
	{
		string fragment = MetalTestShaders.Fragment(string.Empty, """
			    output.SV_Target0 = float4(input.TEXCOORD0.xy, 0.0, 1.0);
			    if (_CUSTOM_FEATURE)
			    {
			        output.SV_Target0 = output.SV_Target0.yxzw;
			    }
			""", "constant bool _CUSTOM_FEATURE [[ function_constant(7) ]];");
		IShader shader = MetalTestShaders.CreateShader(BuildTarget.iOS,
		[
			(ShaderType.Vertex, MetalTestShaders.PassThroughVertex, []),
			(ShaderType.Fragment, fragment, []),
		]);

		PassReport pass = ShaderDecompilation.Decompile(shader).Passes.Single();
		VariantReport variant = pass.Variants.Single();
		StageReport fragmentStage = variant.Stages.Single(s => s.Stage == nameof(ShaderType.Fragment));

		using (Assert.Multiple())
		{
			await Assert.That(fragmentStage.Status).IsEqualTo(DecompilationStatus.Partial);
			await Assert.That(fragmentStage.Reasons).Contains("Function constant _CUSTOM_FEATURE is assumed to be false.");
			await Assert.That(variant.Status).IsEqualTo(DecompilationStatus.Partial);
			await Assert.That(variant.Stages.Single(s => s.Stage == nameof(ShaderType.Vertex)).Status).IsEqualTo(DecompilationStatus.Ok);
			await Assert.That(pass.HlslProgram).Contains("// Note: Function constant _CUSTOM_FEATURE is assumed to be false.");
		}
	}

	[Test]
	public async Task DeeplyNestedProgramFailsItsStage()
	{
		string expression = new string('(', 200) + "input.TEXCOORD0.x" + new string(')', 200);
		string fragment = MetalTestShaders.Fragment(string.Empty, $"    output.SV_Target0 = float4({expression});");
		IShader shader = MetalTestShaders.CreateShader(BuildTarget.iOS,
		[
			(ShaderType.Vertex, MetalTestShaders.PassThroughVertex, []),
			(ShaderType.Fragment, fragment, []),
		]);

		PassReport pass = ShaderDecompilation.Decompile(shader).Passes.Single();
		StageReport fragmentStage = pass.Variants.Single().Stages.Single(s => s.Stage == nameof(ShaderType.Fragment));

		using (Assert.Multiple())
		{
			await Assert.That(fragmentStage.Status).IsEqualTo(DecompilationStatus.Failed);
			await Assert.That(fragmentStage.Reasons.Single()).StartsWith("MslSyntaxException: Nesting deeper than 128 levels");
			await Assert.That(pass.HlslProgram).Contains("// ERROR: the fragment program could not be translated; this is a stub.");
		}
	}

	private static PassReport DecompileNormalMapShader(BuildTarget buildTarget)
	{
		IShader shader = MetalTestShaders.CreateShader(buildTarget,
		[
			(ShaderType.Vertex, MetalTestShaders.PassThroughVertex, []),
			(ShaderType.Fragment, MetalTestShaders.Fragment(NormalMapParameters, NormalMapBody), []),
		], "_BumpMap");
		return ShaderDecompilation.Decompile(shader).Passes.Single();
	}

	private static async Task AssertCompiles(PassReport pass)
	{
		if (!D3DShaderCompiler.IsAvailable)
		{
			return;
		}
		foreach (VariantReport variant in pass.Variants)
		{
			foreach (StageReport stage in variant.Stages)
			{
				D3DCompileResult compiled = D3DShaderCompiler.Compile(pass.HlslProgram, stage.EntryPoint, stage.Profile, variant.Defines);
				await Assert.That(compiled.Success).IsTrue().Because($"{stage.Stage}: {compiled.Messages}");
			}
		}
	}
}
