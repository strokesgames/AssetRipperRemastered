using AssetRipper.Assets.Collections;
using AssetRipper.Assets.Generics;
using AssetRipper.Export.Tests.ShaderDecompiler.Geometry;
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
using AssetRipper.SourceGenerated.Subclasses.SerializedPass;
using AssetRipper.SourceGenerated.Subclasses.SerializedPlayerSubProgram;
using AssetRipper.SourceGenerated.Subclasses.SerializedProgram;
using AssetRipper.SourceGenerated.Subclasses.SerializedShader;
using AssetRipper.SourceGenerated.Subclasses.SerializedSubShader;
using AssetRipper.Tools.ShaderDecompilerTester;
using System.Text.Json;
using TUnit.Assertions.Enums;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Dxil;

/// <summary>
/// Whole shader assets whose geometry, hull and domain programs were compiled with DXC (<c>#pragma use_dxc</c>): the pass
/// is written with all of its stages, and the tester's DXC check compiles and compares them.
/// </summary>
internal class DxilPassWriterTests
{
	private static readonly UnityVersion Unity2022 = new(2022, 3, 62);

	private const string WaveGeometrySource = """
		cbuffer UnityPerMaterial { float4 _BaseColor; float _Extrude; };
		struct appdata { float4 positionOS : POSITION; float3 normalOS : NORMAL; };
		struct v2g { float3 positionWS : TEXCOORD0; float3 normalWS : TEXCOORD1; };
		struct g2f { float4 positionCS : SV_POSITION; float shade : TEXCOORD0; };
		v2g vert(appdata v) { v2g o; o.positionWS = v.positionOS.xyz; o.normalWS = v.normalOS; return o; }
		[maxvertexcount(3)]
		void geom(triangle v2g input[3], inout TriangleStream<g2f> stream)
		{
			[unroll] for (int i = 0; i < 3; i++)
			{
				g2f o;
				o.positionCS = float4(input[i].positionWS + input[i].normalWS * _Extrude, 1.0);
				o.shade = WaveActiveSum(input[i].normalWS.y);
				stream.Append(o);
			}
		}
		float4 frag(g2f i) : SV_Target { return _BaseColor * i.shade; }
		""";

	[Test]
	public async Task DxilGeometryPassIsWrittenWithItsGeometryStage()
	{
		IShader shader = CreateShader(GeometryPassWriterTests.GeometrySource,
		[
			(ShaderType.Vertex, "vert", "vs_6_0", ShaderGpuProgramType55.DX11VertexSM50),
			(ShaderType.Geometry, "geom", "gs_6_0", ShaderGpuProgramType55.DX11GeometrySM50),
			(ShaderType.Fragment, "frag", "ps_6_0", ShaderGpuProgramType55.DX11PixelSM50),
		]);

		ShaderDecompilationResult result = ShaderDecompilation.Decompile(shader);
		PassReport pass = result.Passes[0];
		StageReport? geometry = pass.Variants[0].Stages.FirstOrDefault(s => s.Stage == "Geometry");

		using (Assert.Multiple())
		{
			await Assert.That(result.Status).IsEqualTo(DecompilationStatus.Ok).Because(string.Join(" ", pass.Reasons));
			await Assert.That(pass.UnsupportedStages).IsEmpty();
			await Assert.That(pass.HlslProgram).Contains("#pragma geometry geom");
			await Assert.That(pass.HlslProgram).Contains("#pragma require geometry");
			await Assert.That(pass.HlslProgram).DoesNotContain("#pragma use_dxc");
			await Assert.That(geometry?.Status).IsEqualTo(DecompilationStatus.Ok);
			await Assert.That(geometry?.Profile).IsEqualTo("gs_5_0");
			await Assert.That(geometry?.EntryPoint).IsEqualTo("geom");
		}
	}

	[Test]
	public async Task DxilTessellationPassIsWrittenWithItsHullAndDomainStages()
	{
		IShader shader = CreateShader(GeometryPassWriterTests.TessellationSource,
		[
			(ShaderType.Vertex, "vert", "vs_6_0", ShaderGpuProgramType55.DX11VertexSM50),
			(ShaderType.Hull, "hull", "hs_6_0", ShaderGpuProgramType55.DX11HullSM50),
			(ShaderType.Domain, "domain", "ds_6_0", ShaderGpuProgramType55.DX11DomainSM50),
			(ShaderType.Fragment, "frag", "ps_6_0", ShaderGpuProgramType55.DX11PixelSM50),
		]);

		ShaderDecompilationResult result = ShaderDecompilation.Decompile(shader);
		PassReport pass = result.Passes[0];

		using (Assert.Multiple())
		{
			await Assert.That(result.Status).IsEqualTo(DecompilationStatus.Ok).Because(string.Join(" ", pass.Reasons));
			await Assert.That(pass.UnsupportedStages).IsEmpty();
			await Assert.That(pass.HlslProgram).Contains("#pragma hull hull");
			await Assert.That(pass.HlslProgram).Contains("#pragma domain domain");
			await Assert.That(pass.HlslProgram).Contains("#pragma require tessellation tessHW");
			await Assert.That(pass.HlslProgram).Contains("float tessfactor[3] : SV_TessFactor;");
			await Assert.That(pass.HlslProgram).Contains("[partitioning(\"integer\")]");
		}
	}

	[Test]
	public async Task WaveOperationsInAGeometryProgramMakeThePassUseDxc()
	{
		IShader shader = CreateShader(WaveGeometrySource,
		[
			(ShaderType.Vertex, "vert", "vs_6_0", ShaderGpuProgramType55.DX11VertexSM50),
			(ShaderType.Geometry, "geom", "gs_6_0", ShaderGpuProgramType55.DX11GeometrySM50),
			(ShaderType.Fragment, "frag", "ps_6_0", ShaderGpuProgramType55.DX11PixelSM50),
		]);

		PassReport pass = ShaderDecompilation.Decompile(shader).Passes[0];

		using (Assert.Multiple())
		{
			await Assert.That(pass.UnsupportedStages).IsEmpty();
			await Assert.That(pass.HlslProgram).Contains("#pragma use_dxc");
			await Assert.That(pass.HlslProgram).Contains("#pragma require WaveMath");
			await Assert.That(pass.HlslProgram).Contains("WaveActiveSum(");
		}
	}

	[Test]
	public async Task TesterCompilesDxilStagesWithDxcAndComparesThem()
	{
		IShader shader = CreateShader(GeometryPassWriterTests.TessellationSource,
		[
			(ShaderType.Vertex, "vert", "vs_6_0", ShaderGpuProgramType55.DX11VertexSM50),
			(ShaderType.Hull, "hull", "hs_6_0", ShaderGpuProgramType55.DX11HullSM50),
			(ShaderType.Domain, "domain", "ds_6_0", ShaderGpuProgramType55.DX11DomainSM50),
			(ShaderType.Fragment, "frag", "ps_6_0", ShaderGpuProgramType55.DX11PixelSM50),
		]);
		Skip.Unless(DxcShaderCompiler.IsAvailable, DxcShaderCompiler.Requirement);
		ShaderDecompilerOptions options = new();
		options.KeepOriginalPrograms = true;
		ShaderDecompilationResult result = ShaderDecompilation.Decompile(shader, options);
		ShaderTestResult test = new(result, "collection", 1, "shaders/Test_Stages.shader", 0.1);

		ShaderTestRunner.CompilePasses(test, D3DShaderCompiler.EnableBackwardsCompatibility, null, true);
		List<CompileResult> compiles = test.Compiles[result.Passes[0].Variants[0]];

		using (Assert.Multiple())
		{
			await Assert.That(compiles.Select(c => c.Stage)).IsEquivalentTo(new[] { "vertex", "fragment", "hull", "domain" }, CollectionOrdering.Matching);
			await Assert.That(compiles.Select(c => c.Profile)).IsEquivalentTo(new[] { "vs_6_0", "ps_6_0", "hs_6_0", "ds_6_0" }, CollectionOrdering.Matching);
			await Assert.That(compiles.All(c => c.Compiler == DxcStageCompiler.CompilerName)).IsTrue();
			await Assert.That(compiles.All(c => c.Success)).IsTrue().Because(string.Join("\n", compiles.Select(c => c.Messages)));
			await Assert.That(compiles.All(c => c.Match is { InterfaceMatches: true, StageDeclarationsMatch: true })).IsTrue()
				.Because(string.Join("\n", compiles.Select(c => string.Join("; ", c.Match?.Mismatches ?? ["not compared"]))));
		}
	}

	[Test]
	public async Task WithoutTheDxcOptionDxilStagesAreCompiledWithFxc()
	{
		IShader shader = CreateShader(GeometryPassWriterTests.GeometrySource,
		[
			(ShaderType.Vertex, "vert", "vs_6_0", ShaderGpuProgramType55.DX11VertexSM50),
			(ShaderType.Geometry, "geom", "gs_6_0", ShaderGpuProgramType55.DX11GeometrySM50),
			(ShaderType.Fragment, "frag", "ps_6_0", ShaderGpuProgramType55.DX11PixelSM50),
		]);
		ShaderDecompilerOptions options = new();
		options.KeepOriginalPrograms = true;
		ShaderDecompilationResult result = ShaderDecompilation.Decompile(shader, options);
		ShaderTestResult test = new(result, "collection", 1, "shaders/Test_Stages.shader", 0.1);

		ShaderTestRunner.CompilePasses(test, D3DShaderCompiler.EnableBackwardsCompatibility, null);
		List<CompileResult> compiles = test.Compiles[result.Passes[0].Variants[0]];

		using (Assert.Multiple())
		{
			await Assert.That(compiles.Select(c => c.Profile)).IsEquivalentTo(new[] { "vs_5_0", "ps_5_0", "gs_5_0" }, CollectionOrdering.Matching);
			await Assert.That(compiles.All(c => c.Compiler == "FXC")).IsTrue();
			await Assert.That(compiles.All(c => c.Success)).IsTrue().Because(string.Join("\n", compiles.Select(c => c.Messages)));
		}
	}

	[Test]
	public async Task StagesCompiledWithDxcLeaveTheSrpBatcherVerdictOfTheRecompiledProgramsUnknown()
	{
		IShader shader = CreateShader(GeometryPassWriterTests.GeometrySource,
		[
			(ShaderType.Vertex, "vert", "vs_6_0", ShaderGpuProgramType55.DX11VertexSM50),
			(ShaderType.Geometry, "geom", "gs_6_0", ShaderGpuProgramType55.DX11GeometrySM50),
			(ShaderType.Fragment, "frag", "ps_6_0", ShaderGpuProgramType55.DX11PixelSM50),
		]);
		Skip.Unless(DxcShaderCompiler.IsAvailable, DxcShaderCompiler.Requirement);
		ShaderDecompilerOptions options = new();
		options.KeepOriginalPrograms = true;
		ShaderDecompilationResult result = ShaderDecompilation.Decompile(shader, options);
		ShaderTestResult dxc = new(result, "collection", 1, "shaders/Test_Stages.shader", 0.1);
		ShaderTestResult fxc = new(result, "collection", 1, "shaders/Test_Stages.shader", 0.1);
		ShaderTestRunner.CompilePasses(dxc, D3DShaderCompiler.EnableBackwardsCompatibility, null, true);
		ShaderTestRunner.CompilePasses(fxc, D3DShaderCompiler.EnableBackwardsCompatibility, null);
		string output = Path.Combine(Path.GetTempPath(), "AssetRipperTests", $"{nameof(DxilPassWriterTests)}_{Guid.NewGuid():N}");
		Directory.CreateDirectory(output);
		try
		{
			SrpBatcherReport.Write(output, [dxc]);
			JsonValueKind withDxc = ReadRecompiledVerdict(output);
			SrpBatcherReport.Write(output, [fxc]);
			JsonValueKind withFxc = ReadRecompiledVerdict(output);

			using (Assert.Multiple())
			{
				await Assert.That(dxc.Compiles.Values.SelectMany(c => c).All(c => c.Compiler == DxcStageCompiler.CompilerName && c.Success)).IsTrue();
				await Assert.That(withDxc).IsEqualTo(JsonValueKind.Null).Because("DXIL has no DXBC reflection data to read the buffers from");
				await Assert.That(withFxc).IsEqualTo(JsonValueKind.String);
			}
		}
		finally
		{
			Directory.Delete(output, true);
		}
	}

	[Test]
	public async Task DxcOptionIsParsed()
	{
		TesterOptions? options = TesterOptions.Parse(["Game", "--out", "Output", "--dxc"]);
		TesterOptions? without = TesterOptions.Parse(["Game", "--out", "Output"]);

		using (Assert.Multiple())
		{
			await Assert.That(options?.Dxc).IsTrue();
			await Assert.That(without?.Dxc).IsFalse();
		}
	}

	private static JsonValueKind ReadRecompiledVerdict(string output)
	{
		using JsonDocument json = JsonDocument.Parse(File.ReadAllText(Path.Combine(output, "srp_batcher.json")));
		return json.RootElement[0].GetProperty("recompiled").ValueKind;
	}

	/// <summary>
	/// Creates a 2022.3 shader with one pass whose stages are compiled from <paramref name="source"/> with DXC, as
	/// <see cref="GeometryPassWriterTests.CreateShader(string, IReadOnlyList{ValueTuple{ShaderType, string, string, ShaderGpuProgramType55}})"/>
	/// does with FXC.
	/// </summary>
	private static IShader CreateShader(string source, IReadOnlyList<(ShaderType Stage, string Entry, string Profile, ShaderGpuProgramType55 Type)> stages)
	{
		Skip.Unless(DxcCompiler.IsAvailable, DxcCompiler.Requirement);
		Skip.Unless(D3DShaderCompiler.IsAvailable, ShaderRoundTrip.Requirement);
		ProcessedAssetCollection collection = AssetCreator.CreateCollection(Unity2022);
		collection.SetLayout(Unity2022, BuildTarget.NoTarget, TransferInstructionFlags.NoTransferInstructionFlags);
		IShader shader = collection.CreateShader();
		ISerializedShader parsedForm = shader.ParsedForm!;
		parsedForm.Name = "Test/Stages";
		ISerializedSubShader subShader = parsedForm.SubShaders.AddNew();
		ISerializedPass pass = subShader.Passes.AddNew();

		int programMask = 0;
		List<byte[]> entries = [];
		foreach ((ShaderType stage, string entry, string profile, ShaderGpuProgramType55 type) in stages)
		{
			programMask |= stage.ToProgramMask();
			ISerializedProgram program = stage switch
			{
				ShaderType.Vertex => pass.ProgVertex,
				ShaderType.Geometry => pass.ProgGeometry,
				ShaderType.Hull => pass.ProgHull,
				ShaderType.Domain => pass.ProgDomain,
				_ => pass.ProgFragment,
			};
			AssetList<SerializedPlayerSubProgram> tier = program.PlayerSubPrograms!.AddNew();
			ISerializedPlayerSubProgram subProgram = tier.AddNew();
			subProgram.BlobIndex = (uint)entries.Count;
			subProgram.GpuProgramType = (sbyte)type;
			byte[] container = DxilRoundTrip.CompileDxil(source, entry, profile);
			// Unity's header before the container: the version and the texture, constant buffer, sampler and UAV counts, and the input primitive.
			entries.Add(ShaderBlobBuilder.SubProgram2021((int)type, [1, 0, 1, 0, 0, 0, .. container], []));
		}
		pass.ProgramMask = (uint)programMask;

		parsedForm.KeywordFlags = [];
		byte[] segment = ShaderBlobBuilder.Segment(true, [.. entries]);
		byte[] compressed = ShaderBlobTests.Compress(segment);
		shader.CompressedBlob = compressed;
		shader.Platforms!.Add((uint)GPUPlatform.D3D11);
		shader.Offsets_AssetList_AssetList_UInt32!.AddNew().Add(0);
		shader.CompressedLengths_AssetList_AssetList_UInt32!.AddNew().Add((uint)compressed.Length);
		shader.DecompressedLengths_AssetList_AssetList_UInt32!.AddNew().Add((uint)segment.Length);
		return shader;
	}
}
