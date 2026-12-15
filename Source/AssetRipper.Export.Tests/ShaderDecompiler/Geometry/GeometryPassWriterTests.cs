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
using AssetRipper.SourceGenerated.Subclasses.SerializedPass;
using AssetRipper.SourceGenerated.Subclasses.SerializedPlayerSubProgram;
using AssetRipper.SourceGenerated.Subclasses.SerializedProgram;
using AssetRipper.SourceGenerated.Subclasses.SerializedShader;
using AssetRipper.SourceGenerated.Subclasses.SerializedSubShader;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Geometry;

/// <summary>
/// Tests for decompiling whole Direct3D 11 shader assets whose pass has geometry, hull or domain programs.
/// </summary>
/// <remarks>
/// The programs are compiled with d3dcompiler_47, which only exists on Windows, so these tests skip elsewhere.
/// </remarks>
internal class GeometryPassWriterTests
{
	private static readonly UnityVersion Unity2022 = new(2022, 3, 62);

	private const string GeometrySource = """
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
				o.shade = input[i].normalWS.y;
				stream.Append(o);
			}
		}
		float4 frag(g2f i) : SV_Target { return _BaseColor * i.shade; }
		""";

	private const string TessellationSource = """
		cbuffer UnityPerMaterial { float _TessFactor; };
		struct appdata { float4 positionOS : POSITION; };
		struct ControlPoint { float3 positionOS : INTERNALTESSPOS; };
		struct Factors { float edge[3] : SV_TessFactor; float inside : SV_InsideTessFactor; };
		struct Varyings { float4 positionCS : SV_POSITION; };
		ControlPoint vert(appdata v) { ControlPoint o; o.positionOS = v.positionOS.xyz; return o; }
		Factors patchConstants(InputPatch<ControlPoint, 3> patch)
		{
			Factors o;
			o.edge[0] = _TessFactor; o.edge[1] = _TessFactor; o.edge[2] = _TessFactor; o.inside = _TessFactor;
			return o;
		}
		[domain("tri")]
		[outputcontrolpoints(3)]
		[outputtopology("triangle_cw")]
		[partitioning("integer")]
		[patchconstantfunc("patchConstants")]
		ControlPoint hull(InputPatch<ControlPoint, 3> patch, uint id : SV_OutputControlPointID) { return patch[id]; }
		[domain("tri")]
		Varyings domain(Factors factors, OutputPatch<ControlPoint, 3> patch, float3 b : SV_DomainLocation)
		{
			Varyings o;
			o.positionCS = float4(patch[0].positionOS * b.x + patch[1].positionOS * b.y + patch[2].positionOS * b.z, 1.0);
			return o;
		}
		float4 frag(Varyings i) : SV_Target { return i.positionCS.z; }
		""";

	[Test]
	public async Task GeometryPassDeclaresTheGeometryStage()
	{
		IShader shader = CreateShader(GeometrySource,
		[
			(ShaderType.Vertex, "vert", "vs_5_0", ShaderGpuProgramType55.DX11VertexSM50),
			(ShaderType.Geometry, "geom", "gs_5_0", ShaderGpuProgramType55.DX11GeometrySM50),
			(ShaderType.Fragment, "frag", "ps_5_0", ShaderGpuProgramType55.DX11PixelSM50),
		]);

		ShaderDecompilationResult result = ShaderDecompilation.Decompile(shader);
		PassReport pass = result.Passes[0];
		StageReport? geometry = pass.Variants[0].Stages.FirstOrDefault(s => s.Stage == "Geometry");

		using (Assert.Multiple())
		{
			await Assert.That(result.Status).IsEqualTo(DecompilationStatus.Ok);
			await Assert.That(pass.UnsupportedStages).IsEmpty();
			await Assert.That(pass.HlslProgram).Contains("#pragma geometry geom");
			await Assert.That(pass.HlslProgram).Contains("#pragma require geometry");
			await Assert.That(pass.HlslProgram).Contains("#pragma target 5.0");
			await Assert.That(geometry?.Status).IsEqualTo(DecompilationStatus.Ok);
			await Assert.That(geometry?.Profile).IsEqualTo("gs_5_0");
			await Assert.That(geometry?.EntryPoint).IsEqualTo("geom");
			await AssertCompiles(pass, "geom", "gs_5_0");
			await AssertCompiles(pass, "vert", "vs_5_0");
			await AssertCompiles(pass, "frag", "ps_5_0");
		}
	}

	[Test]
	public async Task TessellationPassDeclaresTheHullAndDomainStages()
	{
		IShader shader = CreateShader(TessellationSource,
		[
			(ShaderType.Vertex, "vert", "vs_5_0", ShaderGpuProgramType55.DX11VertexSM50),
			(ShaderType.Hull, "hull", "hs_5_0", ShaderGpuProgramType55.DX11HullSM50),
			(ShaderType.Domain, "domain", "ds_5_0", ShaderGpuProgramType55.DX11DomainSM50),
			(ShaderType.Fragment, "frag", "ps_5_0", ShaderGpuProgramType55.DX11PixelSM50),
		]);

		ShaderDecompilationResult result = ShaderDecompilation.Decompile(shader);
		PassReport pass = result.Passes[0];

		using (Assert.Multiple())
		{
			await Assert.That(result.Status).IsEqualTo(DecompilationStatus.Ok);
			await Assert.That(pass.UnsupportedStages).IsEmpty();
			await Assert.That(pass.HlslProgram).Contains("#pragma hull hull");
			await Assert.That(pass.HlslProgram).Contains("#pragma domain domain");
			await Assert.That(pass.HlslProgram).Contains("#pragma require tessellation tessHW");
			await Assert.That(pass.HlslProgram).DoesNotContain("#pragma geometry");
			await Assert.That(pass.Variants[0].Stages.Select(s => s.Stage)).IsEquivalentTo(new[] { "Vertex", "Hull", "Domain", "Fragment" });
			await AssertCompiles(pass, "hull", "hs_5_0");
			await AssertCompiles(pass, "domain", "ds_5_0");
		}
	}

	[Test]
	public async Task GeometryProgramThatCannotBeConvertedLeavesTheVertexAndFragmentPrograms()
	{
		IShader shader = CreateShader(GeometrySource,
		[
			(ShaderType.Vertex, "vert", "vs_5_0", ShaderGpuProgramType55.DX11VertexSM50),
			(ShaderType.Geometry, string.Empty, "gs_5_0", ShaderGpuProgramType55.DX11GeometrySM50),
			(ShaderType.Fragment, "frag", "ps_5_0", ShaderGpuProgramType55.DX11PixelSM50),
		]);

		ShaderDecompilationResult result = ShaderDecompilation.Decompile(shader);
		PassReport pass = result.Passes[0];

		using (Assert.Multiple())
		{
			await Assert.That(pass.Status).IsEqualTo(DecompilationStatus.Partial);
			await Assert.That(pass.UnsupportedStages).IsEquivalentTo(new[] { "Geometry" });
			await Assert.That(pass.Reasons.Any(r => r.Contains("without its geometry programs", StringComparison.Ordinal))).IsTrue();
			await Assert.That(pass.HlslProgram).DoesNotContain("#pragma geometry");
			await Assert.That(pass.Variants[0].Stages.First(s => s.Stage == "Geometry").Status).IsEqualTo(DecompilationStatus.Failed);
			await AssertCompiles(pass, "vert", "vs_5_0");
		}
	}

	private static async Task AssertCompiles(PassReport pass, string entryPoint, string profile)
	{
		D3DCompileResult compiled = D3DShaderCompiler.Compile(pass.HlslProgram, entryPoint, profile, pass.Variants[0].Defines);
		await Assert.That(compiled.Success).IsTrue().Because($"{entryPoint}: {compiled.Messages}\n{pass.HlslProgram}");
	}

	/// <summary>
	/// Creates a 2022.3 shader with one pass whose stages are compiled from <paramref name="source"/>; a stage without an
	/// entry point gets program data that is not a DXBC container.
	/// </summary>
	private static IShader CreateShader(string source, IReadOnlyList<(ShaderType Stage, string Entry, string Profile, ShaderGpuProgramType55 Type)> stages)
	{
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
			byte[] container = entry.Length == 0 ? [1, 2, 3, 4] : D3DShaderCompiler.Compile(source, entry, profile, []).Bytecode;
			// Unity's header before the container: the version and the texture, constant buffer, sampler and UAV counts, and the input primitive.
			entries.Add(ShaderBlobBuilder.SubProgram2021((int)type, [1, 0, 1, 0, 0, 0, .. container]));
		}
		pass.ProgramMask = (uint)programMask;

		parsedForm.KeywordFlags = new byte[parsedForm.KeywordNames!.Count];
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
