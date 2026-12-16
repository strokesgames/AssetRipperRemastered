using AssetRipper.Assets.Collections;
using AssetRipper.Assets.Generics;
using AssetRipper.IO.Files;
using AssetRipper.IO.Files.SerializedFiles;
using AssetRipper.Primitives;
using AssetRipper.ShaderDecompiler;
using AssetRipper.ShaderDecompiler.Results;
using AssetRipper.ShaderDecompiler.Validation;
using AssetRipper.SourceGenerated;
using AssetRipper.SourceGenerated.Classes.ClassID_48;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader.GpuProgramType;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader.SerializedShader;
using AssetRipper.SourceGenerated.Subclasses.SerializedPass;
using AssetRipper.SourceGenerated.Subclasses.SerializedPlayerSubProgram;
using AssetRipper.SourceGenerated.Subclasses.SerializedProperty;
using AssetRipper.SourceGenerated.Subclasses.SerializedShader;
using AssetRipper.SourceGenerated.Subclasses.SerializedSubShader;
using System.Text;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Gles;

/// <summary>
/// Tests for decompiling the OpenGL ES programs of a whole shader asset, from the platform blob to the ShaderLab text.
/// </summary>
internal class GlesPassProgramWriterTests
{
	private static readonly UnityVersion Unity2022 = new(2022, 3, 62);

	[Test]
	public async Task KeywordVariantsBecomeBranchesWithKeywordPragmas()
	{
		string plain = GlesTestPrograms.Fragment("uniform mediump vec4 _Color;", "SV_Target0 = _Color;");
		string fog = GlesTestPrograms.Fragment("uniform mediump vec4 _Color; uniform mediump vec4 unity_FogColor;", "SV_Target0 = _Color + unity_FogColor;");
		IShader shader = CreateShader([(plain, []), (fog, ["FOG_LINEAR"])]);

		ShaderDecompilationResult result = ShaderDecompilation.Decompile(shader);
		PassReport pass = result.Passes.Single();

		using (Assert.Multiple())
		{
			await Assert.That(result.Platform).IsEqualTo(GPUPlatform.Gles3x);
			await Assert.That(result.Status).IsEqualTo(DecompilationStatus.Ok);
			await Assert.That(pass.VariantsEmitted).IsEqualTo(2);
			await Assert.That(pass.HlslProgram).Contains("#pragma multi_compile __ FOG_LINEAR");
			await Assert.That(pass.HlslProgram).Contains("#pragma target 3.5");
			await Assert.That(pass.HlslProgram).Contains("#if defined(FOG_LINEAR)\n");
			await Assert.That(pass.HlslProgram).Contains("float4 _Color;");
			await Assert.That(pass.Variants.SelectMany(v => v.Stages).Select(s => s.Profile).Distinct(StringComparer.Ordinal)).IsEquivalentTo(new string[] { "vs_4_0", "ps_4_0" });
			// No branch declares _Color or unity_FogColor differently, so both are declared once before the branches.
			await Assert.That(pass.HlslProgram.IndexOf("float4 _Color;", StringComparison.Ordinal)).IsLessThan(pass.HlslProgram.IndexOf("#if DECOMPILED_VARIANT == 0", StringComparison.Ordinal));
			await Assert.That(pass.HlslProgram.IndexOf("float4 unity_FogColor;", StringComparison.Ordinal)).IsLessThan(pass.HlslProgram.IndexOf("#if DECOMPILED_VARIANT == 0", StringComparison.Ordinal));
			await Assert.That(pass.HlslProgram.Split("float4 _Color;").Length).IsEqualTo(2);
		}
	}

	[Test]
	public async Task DesktopOpenGLProgramsAreDecompiledToo()
	{
		string vertex = GlesTestPrograms.PassThroughVertex.Replace("#version 300 es", "#version 410", StringComparison.Ordinal);
		string fragment = "#version 410\nin vec2 vs_TEXCOORD0;\nlayout(location = 0) out vec4 SV_Target0;\nvoid main()\n{\n    SV_Target0 = vec4(vs_TEXCOORD0, 0.0, 1.0);\n    return;\n}\n";
		IShader shader = CreateShader([(GlesTestPrograms.Program(vertex, fragment), [])], GPUPlatform.GlCore, ShaderGpuProgramType55.GLCore41);

		ShaderDecompilationResult result = ShaderDecompilation.Decompile(shader);

		using (Assert.Multiple())
		{
			await Assert.That(result.Platform).IsEqualTo(GPUPlatform.GlCore);
			await Assert.That(result.Status).IsEqualTo(DecompilationStatus.Ok);
			await Assert.That(result.Passes.Single().HlslProgram).Contains("// Translated from GLSL 410.");
			await Assert.That(result.Passes.Single().HlslProgram).Contains("o.color = float4(i.texcoord, 0.0, 1.0);");
		}
	}

	[Test]
	public async Task UntranslatableProgramFailsItsVariantWithAStub()
	{
		string plain = GlesTestPrograms.Fragment("uniform mediump vec4 _Color;", "SV_Target0 = _Color;");
		string external = GlesTestPrograms.Program("#version 300 es\nlayout(std140) uniform Data { vec4 value; } data[2];\nvoid main() { gl_Position = data[0].value; }", "#version 300 es\nvoid main() { }");
		IShader shader = CreateShader([(plain, []), (external, ["_EXTERNAL"])]);

		ShaderDecompilationResult result = ShaderDecompilation.Decompile(shader);
		PassReport pass = result.Passes.Single();
		VariantReport failed = pass.Variants.Single(v => v.Keywords.Contains("_EXTERNAL"));

		using (Assert.Multiple())
		{
			await Assert.That(pass.Status).IsEqualTo(DecompilationStatus.Partial);
			await Assert.That(failed.Status).IsEqualTo(DecompilationStatus.Failed);
			await Assert.That(failed.Stages.All(s => s.Status == DecompilationStatus.Failed)).IsTrue();
			await Assert.That(failed.Stages[0].Reasons[0]).Contains("Arrays of uniform blocks");
			await Assert.That(pass.HlslProgram).Contains("// The GLSL program could not be translated:");
		}
	}

	[Test]
	public async Task EveryVariantOfTheBlockCompiles()
	{
		Skip.Unless(D3DShaderCompiler.IsAvailable, ShaderRoundTrip.Requirement);
		string plain = GlesTestPrograms.Fragment("uniform mediump sampler2D _MainTex;", "SV_Target0 = texture(_MainTex, vs_TEXCOORD0);");
		string tinted = GlesTestPrograms.Fragment("uniform mediump sampler2D _MainTex; uniform mediump vec4 _Color;", "SV_Target0 = texture(_MainTex, vs_TEXCOORD0) * _Color;");
		IShader shader = CreateShader([(plain, []), (tinted, ["_TINT"])]);

		PassReport pass = ShaderDecompilation.Decompile(shader).Passes.Single();

		using (Assert.Multiple())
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

	[Test]
	[Arguments(BuildTarget.Android, "hlsl_normalMapForMobile")]
	[Arguments(BuildTarget.StandaloneWin64Player, "glsl_normalMapAsRgb")]
	[Arguments(BuildTarget.WebGL, "glsl_normalMapAsRgb")]
	public async Task NormalMapSamplesAreConvertedForTheBuildTarget(BuildTarget buildTarget, string helper)
	{
		// Mobile programs read normal maps as RGB or take x from alpha; others read RGB or multiply red by alpha.
		string program = GlesTestPrograms.Fragment("uniform mediump sampler2D _BumpMap;", "SV_Target0 = texture(_BumpMap, vs_TEXCOORD0);");
		IShader shader = CreateShader([(program, [])], GPUPlatform.Gles3x, ShaderGpuProgramType55.GLES3, buildTarget, ["_BumpMap"]);

		PassReport pass = ShaderDecompilation.Decompile(shader).Passes.Single();

		using (Assert.Multiple())
		{
			await Assert.That(pass.Status).IsEqualTo(DecompilationStatus.Ok);
			await Assert.That(pass.HlslProgram).Contains($"o.color = {helper}(_BumpMap.Sample(sampler_BumpMap, i.texcoord));");
			await Assert.That(pass.HlslProgram).Contains($"float4 {helper}(float4 packed)");
		}
	}

	[Test]
	public async Task DeeplyNestedProgramFailsItsVariantWithAStub()
	{
		string expression = new string('(', 200) + "vs_TEXCOORD0.x" + new string(')', 200);
		string program = GlesTestPrograms.Fragment(string.Empty, $"SV_Target0 = vec4({expression});");
		IShader shader = CreateShader([(program, [])]);

		PassReport pass = ShaderDecompilation.Decompile(shader).Passes.Single();
		VariantReport variant = pass.Variants.Single();

		using (Assert.Multiple())
		{
			await Assert.That(variant.Status).IsEqualTo(DecompilationStatus.Failed);
			await Assert.That(variant.Stages.All(s => s.Status == DecompilationStatus.Failed)).IsTrue();
			await Assert.That(variant.Stages[1].Reasons[0]).Contains("more than 128 levels deep");
			await Assert.That(pass.HlslProgram).Contains("// The GLSL program could not be translated:");
		}
	}

	[Test]
	[Arguments(CullMode.Off, true)]
	[Arguments(CullMode.Back, false)]
	public async Task FullscreenTrianglesAreFlippedOnlyInPassesThatCullNothing(CullMode cull, bool flipped)
	{
		IShader shader = CreateShader([(GlesTestPrograms.Program(GlesClipSpaceTests.BlitVertex, GlesClipSpaceTests.BlitFragment), [])]);
		shader.ParsedForm!.SubShaders[0].Passes[0].State.Culling.Value = (float)cull;

		PassReport pass = ShaderDecompilation.Decompile(shader).Passes.Single();

		using (Assert.Multiple())
		{
			await Assert.That(pass.Status).IsEqualTo(DecompilationStatus.Ok);
			await Assert.That(pass.HlslProgram).Contains("return glsl_toApiClipSpace(o);");
			await Assert.That(pass.HlslProgram.Contains("o.positionCS.y = -o.positionCS.y;", StringComparison.Ordinal)).IsEqualTo(flipped);
		}
	}

	/// <summary>
	/// Creates a 2022.3 shader with one pass whose vertex program has one GLES3 sub-program per entry of <paramref name="programs"/>.
	/// </summary>
	private static IShader CreateShader(IReadOnlyList<(string Source, string[] Keywords)> programs)
	{
		return CreateShader(programs, GPUPlatform.Gles3x, ShaderGpuProgramType55.GLES3);
	}

	/// <summary>
	/// Creates a 2022.3 shader with one pass whose vertex program has one sub-program of <paramref name="programType"/> per entry of
	/// <paramref name="programs"/>, in the blob of <paramref name="platform"/>.
	/// </summary>
	private static IShader CreateShader(IReadOnlyList<(string Source, string[] Keywords)> programs, GPUPlatform platform, ShaderGpuProgramType55 programType)
	{
		return CreateShader(programs, platform, programType, BuildTarget.NoTarget, []);
	}

	/// <summary>
	/// Creates a shader as <see cref="CreateShader(IReadOnlyList{ValueTuple{string, string[]}}, GPUPlatform, ShaderGpuProgramType55)"/> does,
	/// in a collection built for <paramref name="buildTarget"/> and with the texture properties <paramref name="normalMaps"/> marked [Normal].
	/// </summary>
	private static IShader CreateShader(IReadOnlyList<(string Source, string[] Keywords)> programs, GPUPlatform platform, ShaderGpuProgramType55 programType, BuildTarget buildTarget, string[] normalMaps)
	{
		ProcessedAssetCollection collection = AssetCreator.CreateCollection(Unity2022);
		collection.SetLayout(Unity2022, buildTarget, TransferInstructionFlags.NoTransferInstructionFlags);
		IShader shader = collection.CreateShader();
		ISerializedShader parsedForm = shader.ParsedForm!;
		parsedForm.Name = "Test/Gles";
		foreach (string normalMap in normalMaps)
		{
			ISerializedProperty property = parsedForm.PropInfo.Props.AddNew();
			property.Name = normalMap;
			property.Description = normalMap;
			property.Type = (int)SerializedPropertyType.Texture;
			property.Flags = (uint)SerializedPropertyFlag.Normal;
		}
		ISerializedSubShader subShader = parsedForm.SubShaders.AddNew();
		ISerializedPass pass = subShader.Passes.AddNew();
		pass.ProgramMask = (uint)(ShaderType.Vertex.ToProgramMask() | ShaderType.Fragment.ToProgramMask());
		AssetList<SerializedPlayerSubProgram> tier = pass.ProgVertex.PlayerSubPrograms!.AddNew();

		List<byte[]> entries = [];
		for (int i = 0; i < programs.Count; i++)
		{
			ISerializedPlayerSubProgram subProgram = tier.AddNew();
			subProgram.BlobIndex = (uint)i;
			subProgram.GpuProgramType = (sbyte)programType;
			foreach (string keyword in programs[i].Keywords)
			{
				int index = parsedForm.KeywordNames!.IndexOf(keyword);
				if (index < 0)
				{
					parsedForm.KeywordNames.Add(keyword);
					index = parsedForm.KeywordNames.Count - 1;
				}
				subProgram.KeywordIndices.Add((ushort)index);
			}
			entries.Add(ShaderBlobBuilder.SubProgram2021((int)programType, Encoding.UTF8.GetBytes(programs[i].Source), programs[i].Keywords));
		}

		parsedForm.KeywordFlags = new byte[parsedForm.KeywordNames!.Count];
		byte[] segment = ShaderBlobBuilder.Segment(true, [.. entries]);
		byte[] compressed = ShaderBlobTests.Compress(segment);
		shader.CompressedBlob = compressed;
		shader.Platforms!.Add((uint)platform);
		shader.Offsets_AssetList_AssetList_UInt32!.AddNew().Add(0);
		shader.CompressedLengths_AssetList_AssetList_UInt32!.AddNew().Add((uint)compressed.Length);
		shader.DecompressedLengths_AssetList_AssetList_UInt32!.AddNew().Add((uint)segment.Length);
		return shader;
	}
}
