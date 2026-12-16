using AssetRipper.Primitives;
using AssetRipper.ShaderDecompiler.Programs;
using AssetRipper.ShaderDecompiler.ShaderGraph;
using AssetRipper.ShaderDecompiler.ShaderGraph.Expressions;
using AssetRipper.ShaderDecompiler.ShaderGraph.Graph;
using AssetRipper.ShaderDecompiler.ShaderGraph.HighDefinition;
using AssetRipper.ShaderDecompiler.ShaderGraph.Programs;
using AssetRipper.ShaderDecompiler.ShaderGraph.Surface;
using AssetRipper.ShaderDecompiler.ShaderGraph.Target;
using AssetRipper.SourceGenerated.Classes.ClassID_48;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader.SerializedShader;
using AssetRipper.SourceGenerated.Subclasses.SerializedProperty;
using AssetRipper.SourceGenerated.Subclasses.SerializedShader;
using AssetRipper.SourceGenerated.Subclasses.SerializedSubShader;
using System.Text.Json;

namespace AssetRipper.Export.Tests.ShaderDecompiler.ShaderGraph;

/// <summary>
/// Tests for rebuilding High Definition Render Pipeline Lit and Unlit graphs: detection, target settings, the HDRP graph objects,
/// the pipeline state of HDRP's passes and the blocks read from its GBuffer and ForwardOnly passes.
/// </summary>
internal class HighDefinitionReconstructionTests
{
	private static readonly HashSet<string> Textures = new(["_BaseMap", "_NormalMap"], StringComparer.Ordinal);

	/// <summary>
	/// A GBuffer pass written the way HDRP's <c>EncodeIntoGBuffer</c> writes a standard Lit surface, with a decal branch that the
	/// pipeline state resolves.
	/// </summary>
	private const string GBufferSource = """
		cbuffer UnityPerMaterial
		{
			float4 _BaseColor;
			float _Metallic;
			float _Smoothness;
			float4 _EmissionTint;
		};
		cbuffer ShaderVariablesGlobal
		{
			float4 unity_SHAr;
			float4 unity_SHAg;
			float4 unity_SHAb;
			float _ProbeExposureScale;
			float _EnableDecals;
		};
		Texture2D<float4> _ExposureTexture;
		Texture2D _BaseMap;
		SamplerState sampler_BaseMap;
		struct GBuffer
		{
			float4 g0 : SV_Target0;
			float4 g1 : SV_Target1;
			float4 g2 : SV_Target2;
			float4 g3 : SV_Target3;
		};
		GBuffer frag(float4 position : SV_POSITION, float4 uv : TEXCOORD0, float3 normal : TEXCOORD1)
		{
			float3 baseColor = _BaseMap.Sample(sampler_BaseMap, uv.xy).rgb * _BaseColor.rgb;
			[branch] if (_EnableDecals != 0)
			{
				baseColor *= 0.5;
			}
			float3 n = normalize(normal);
			float3 diffuse = baseColor * (1 - _Metallic);
			float3 fresnel = lerp(0.04, baseColor, _Metallic);
			float4 n1 = float4(n, 1);
			float3 ambient = float3(dot(unity_SHAr, n1), dot(unity_SHAg, n1), dot(unity_SHAb, n1));
			float exposure = _ExposureTexture.Load(int3(0, 0, 0)).x * _ProbeExposureScale;
			float3 lighting = (ambient * diffuse + _EmissionTint.rgb) * exposure;
			GBuffer o;
			o.g0 = float4(diffuse, 1);
			o.g1 = float4(n * 0.5 + 0.5, 1 - _Smoothness);
			o.g2 = float4(saturate(1.055 * pow(abs(fresnel), 1 / 2.4) - 0.055), 0);
			o.g3 = float4(all(lighting == 0) ? float3(2048, 1, 1024) : lighting, 0);
			return o;
		}
		""";

	private static GraphPassProgram Pass(string name, ProgramEvaluation? fragment, ProgramEvaluation? vertex = null)
	{
		return new GraphPassProgram(null!, name, name, ShaderKeywordSet.Empty, vertex, fragment);
	}

	private static GraphTargetSettings Settings(GraphTargetKind kind)
	{
		GraphTargetSettings settings = new();
		settings.Kind = kind;
		settings.HighDefinition = new HighDefinitionTargetSettings();
		return settings;
	}

	private static ISerializedShader CreateShader(string name, params (string Key, string Value)[] tags)
	{
		IShader shader = AssetCreator.CreateCollection(new UnityVersion(2022, 3, 9)).CreateShader();
		ISerializedShader parsed = shader.ParsedForm!;
		parsed.Name = name;
		ISerializedSubShader subShader = parsed.SubShaders.AddNew();
		foreach ((string key, string value) in tags)
		{
			subShader.Tags.Tags.Add(key, value);
		}
		return parsed;
	}

	private static void AddFloat(ISerializedShader shader, string name, float value)
	{
		ISerializedProperty property = shader.PropInfo.Props.AddNew();
		property.Name = name;
		property.Description = name;
		property.Type = (int)SerializedPropertyType.Float;
		property.Flags = (uint)SerializedPropertyFlag.HideInInspector;
		property.DefValue_0_ = value;
	}

	[Test]
	public async Task HighDefinitionLitAndUnlitGraphsAreRecognized()
	{
		ISerializedShader lit = CreateShader("Shader Graphs/Lit", ("ShaderGraphShader", "true"), ("ShaderGraphTargetId", "HDLitSubTarget"));
		ISerializedShader unlit = CreateShader("Shader Graphs/Unlit", ("ShaderGraphShader", "true"), ("ShaderGraphTargetId", "HDUnlitSubTarget"));
		ISerializedShader untagged = CreateShader("Shader Graphs/Old", ("RenderPipeline", "HDRenderPipeline"), ("RenderType", "HDLitShader"));
		ISerializedShader fog = CreateShader("HDRP/Fog", ("ShaderGraphShader", "true"), ("ShaderGraphTargetId", "FogVolumeSubTarget"));

		using (Assert.Multiple())
		{
			await Assert.That(ShaderGraphDetector.Detect(lit, out _)).IsEqualTo(GraphTargetKind.HighDefinitionLit);
			await Assert.That(ShaderGraphDetector.Detect(unlit, out _)).IsEqualTo(GraphTargetKind.HighDefinitionUnlit);
			await Assert.That(ShaderGraphDetector.Detect(untagged, out string untaggedId)).IsEqualTo(GraphTargetKind.HighDefinitionLit);
			await Assert.That(untaggedId).IsEqualTo("HDLitSubTarget");
			await Assert.That(ShaderGraphDetector.Detect(fog, out _)).IsEqualTo(GraphTargetKind.Unsupported);
		}
	}

	[Test]
	public async Task TargetSettingsComeFromTheDefaultsOfTheInjectedProperties()
	{
		ISerializedShader shader = CreateShader("Shader Graphs/Glass", ("ShaderGraphShader", "true"), ("ShaderGraphTargetId", "HDLitSubTarget"));
		AddFloat(shader, "_SurfaceType", 1);
		AddFloat(shader, "_RenderQueueType", 4);
		AddFloat(shader, "_BlendMode", 4);
		AddFloat(shader, "_AlphaCutoffEnable", 1);
		AddFloat(shader, "_DoubleSidedEnable", 1);
		AddFloat(shader, "_DoubleSidedNormalMode", 1);
		AddFloat(shader, "_TransparentZWrite", 1);
		AddFloat(shader, "_SupportDecals", 0);

		GraphTargetSettings settings = HighDefinitionTargetReader.Read(shader, GraphTargetKind.HighDefinitionLit, new HashSet<string>(StringComparer.Ordinal), false);
		HighDefinitionTargetSettings hd = settings.HighDefinition!;

		using (Assert.Multiple())
		{
			await Assert.That(hd.SurfaceType).IsEqualTo(1);
			await Assert.That(hd.RenderingPass).IsEqualTo(4);
			await Assert.That(hd.BlendMode).IsEqualTo(4);
			await Assert.That(hd.AlphaTest).IsTrue();
			await Assert.That(hd.DoubleSidedMode).IsEqualTo(3).Because("the Mirror normal mode is HDRP's MirroredNormals");
			await Assert.That(hd.ZWrite).IsTrue();
			await Assert.That(hd.ReceiveDecals).IsFalse();
			await Assert.That(settings.SurfaceType).IsEqualTo(1);
			await Assert.That(HighDefinitionTargetReader.Injected).Contains("_StencilRefGBuffer");
		}
	}

	[Test]
	public async Task GraphIsWrittenWithTheHighDefinitionTargetAndItsData()
	{
		GraphTargetSettings litSettings = Settings(GraphTargetKind.HighDefinitionLit);
		litSettings.HighDefinition!.SurfaceType = 1;
		litSettings.HighDefinition.AlphaTest = true;
		List<JsonElement> lit = ShaderGraphWriterTests.Parse(ShaderGraphJsonWriter.Write(new GraphDocument("Tests/Lit", "Tests", litSettings)));
		List<JsonElement> unlit = ShaderGraphWriterTests.Parse(ShaderGraphJsonWriter.Write(new GraphDocument("Tests/Unlit", "Tests", Settings(GraphTargetKind.HighDefinitionUnlit))));

		JsonElement target = lit.Single(o => o.GetProperty("m_Type").GetString()!.EndsWith(".HDTarget", StringComparison.Ordinal));
		HashSet<string> ids = [.. lit.Select(o => o.GetProperty("m_ObjectId").GetString()!)];
		string[] dataTypes = [.. target.GetProperty("m_Datas").EnumerateArray()
			.Select(d => lit.Single(o => o.GetProperty("m_ObjectId").GetString() == d.GetProperty("m_Id").GetString()).GetProperty("m_Type").GetString()!.Split('.')[^1])];
		JsonElement system = lit.Single(o => o.GetProperty("m_Type").GetString()!.EndsWith(".SystemData", StringComparison.Ordinal));
		string[] unlitTypes = [.. unlit.Select(o => o.GetProperty("m_Type").GetString()!.Split('.')[^1])];

		using (Assert.Multiple())
		{
			await Assert.That(ids).Contains(target.GetProperty("m_ActiveSubTarget").GetProperty("m_Id").GetString()!);
			await Assert.That(dataTypes).IsEquivalentTo(["SystemData", "BuiltinData", "LightingData", "HDLitData"]);
			await Assert.That(lit.Any(o => o.GetProperty("m_Type").GetString() == "UnityEditor.Rendering.HighDefinition.ShaderGraph.HDLitSubTarget")).IsTrue();
			await Assert.That(system.GetProperty("m_SurfaceType").GetInt32()).IsEqualTo(1);
			await Assert.That(system.GetProperty("m_AlphaTest").GetBoolean()).IsTrue();
			await Assert.That(system.GetProperty("m_Version").GetInt32()).IsEqualTo(1);
			await Assert.That(unlitTypes).Contains("HDUnlitSubTarget");
			await Assert.That(unlitTypes).Contains("HDUnlitData");
			await Assert.That(unlitTypes).DoesNotContain("LightingData");
			await Assert.That(unlitTypes).DoesNotContain("UniversalTarget");
		}
	}

	[Test]
	public async Task PipelineStateResolvesDecalsAndRecognizesCameraRelativeInputs()
	{
		SgExpressionFactory factory = new();
		HighDefinitionPipelineState state = new(factory, new Dictionary<string, float[]>(StringComparer.Ordinal) { ["_BlendMode"] = [0, 0, 0, 0] });
		SgExpression color = factory.Source(new SgSource(SgSourceKind.Property, "_BaseColor", 0));
		SgExpression decals = factory.Source(new SgSource(SgSourceKind.Global, "_EnableDecals", 0));
		SgExpression withDecals = factory.Select(factory.Compare(SgCompare.NotEqual, decals, factory.Constant(0), true), factory.Multiply(color, factory.Constant(0.5f)), color);
		SgExpression blendMode = factory.Select(factory.Compare(SgCompare.Equal, factory.Source(new SgSource(SgSourceKind.Property, "_BlendMode", 0)), factory.Constant(0), false), color, factory.Constant(1));
		SgExpression camera = factory.Source(new SgSource(SgSourceKind.Global, "_WorldSpaceCameraPos_Internal", 1));
		// TransformWorldToObject(GetAbsolutePositionWS(positionRWS)), row 0, as the compiler distributes it.
		List<SgExpression> objectTerms = [];
		for (int k = 0; k < 3; k++)
		{
			SgExpression w = factory.Source(new SgSource(SgSourceKind.Global, "unity_WorldToObject", k));
			objectTerms.Add(factory.Multiply(w, factory.Source(new SgSource(SgSourceKind.Semantic, SgSource.PositionWorld, k))));
			objectTerms.Add(factory.Multiply(w, factory.Source(new SgSource(SgSourceKind.Global, "_WorldSpaceCameraPos_Internal", k))));
		}
		objectTerms.Add(factory.Source(new SgSource(SgSourceKind.Global, "unity_WorldToObject", 3)));

		using (Assert.Multiple())
		{
			await Assert.That(state.Simplify(withDecals)).IsSameReferenceAs(color);
			await Assert.That(state.Simplify(blendMode)).IsSameReferenceAs(color);
			await Assert.That(state.Simplify(camera)).IsSameReferenceAs(factory.Source(new SgSource(SgSourceKind.Global, "_WorldSpaceCameraPos", 1)));
			await Assert.That(state.Simplify(factory.Add(objectTerms))).IsSameReferenceAs(factory.Source(new SgSource(SgSourceKind.Semantic, SgSource.PositionObject, 0)));
		}
	}

	[Test]
	public async Task InjectedVectorDefaultsAreSubstitutedPerComponentAndTheDoubleSidedFlipIsResolvedForAFrontFace()
	{
		SgExpressionFactory factory = new();
		Dictionary<string, float[]> defaults = new(StringComparer.Ordinal);
		defaults.Add("_EmissionColor", [1, 0.5f, 0.25f, 1]);
		// HDRP's default for the Mirror normal mode.
		defaults.Add("_DoubleSidedConstants", [1, 1, -1, 0]);
		HighDefinitionPipelineState state = new(factory, defaults);
		SgExpression Property(string name, int component)
		{
			return factory.Source(new SgSource(SgSourceKind.Property, name, component));
		}
		// ApplyDoubleSidedFlipOrMirror: the normal times (isFrontFace ? 1.0 : doubleSidedConstants.z).
		SgExpression face = factory.Compare(SgCompare.NotEqual, factory.Source(new SgSource(SgSourceKind.Semantic, SgSource.FrontFace, 0)), factory.Constant(0), true);
		SgExpression normal = factory.Source(new SgSource(SgSourceKind.Semantic, SgSource.NormalWorld, 0));
		SgExpression flipped = factory.Multiply(normal, factory.Select(face, factory.Constant(1), Property("_DoubleSidedConstants", 2)));

		using (Assert.Multiple())
		{
			await Assert.That(state.Simplify(Property("_EmissionColor", 1)).IsConstant(0.5f)).IsTrue();
			await Assert.That(state.Simplify(Property("_EmissionColor", 2)).IsConstant(0.25f)).IsTrue();
			await Assert.That(state.Simplify(Property("_DoubleSidedConstants", 2)).IsConstant(1)).IsTrue();
			await Assert.That(state.Simplify(Property("_DoubleSidedConstants", 3)).IsConstant(0)).IsTrue();
			await Assert.That(state.Simplify(flipped)).IsSameReferenceAs(normal);
		}
	}

	[Test]
	public async Task LitBlocksAreSolvedFromTheGBufferEncoding()
	{
		SgExpressionFactory factory = new();
		ProgramEvaluation gbuffer = GraphTestPrograms.Evaluate(GBufferSource, "frag", "ps_5_0", factory, new() { ["TEXCOORD1"] = SgSource.NormalWorld });
		HighDefinitionPipelineState state = new(factory, new Dictionary<string, float[]>(StringComparer.Ordinal));
		state.Apply(gbuffer);
		GraphTargetSettings settings = Settings(GraphTargetKind.HighDefinitionLit);
		HighDefinitionPasses passes = new();
		passes.Surface = Pass("GBuffer", gbuffer);

		HighDefinitionSurfaceExtractor extractor = new(factory, new SurfaceExtractor(factory, Textures, settings), settings);
		Dictionary<SurfaceBlockKind, SurfaceBlock> blocks = extractor.Extract(GraphTargetKind.HighDefinitionLit, passes);

		using (Assert.Multiple())
		{
			await Assert.That(blocks[SurfaceBlockKind.BaseColor].Status).IsEqualTo(SurfaceBlockStatus.Recovered);
			await Assert.That(SgExpressionQueries.Reads(blocks[SurfaceBlockKind.BaseColor].Lanes![0], SgSourceKind.Property, "_BaseColor")).IsTrue();
			await Assert.That(SgExpressionQueries.Reads(blocks[SurfaceBlockKind.BaseColor].Lanes![0], SgSourceKind.Global, "_EnableDecals")).IsFalse();
			await Assert.That(blocks[SurfaceBlockKind.Metallic].Lanes![0]).IsSameReferenceAs(factory.Source(new SgSource(SgSourceKind.Property, "_Metallic", 0)));
			await Assert.That(blocks[SurfaceBlockKind.Smoothness].Lanes![0]).IsSameReferenceAs(factory.Source(new SgSource(SgSourceKind.Property, "_Smoothness", 0)));
			await Assert.That(blocks[SurfaceBlockKind.Emission].Status).IsEqualTo(SurfaceBlockStatus.Recovered);
			await Assert.That(blocks[SurfaceBlockKind.Emission].Lanes![2]).IsSameReferenceAs(factory.Source(new SgSource(SgSourceKind.Property, "_EmissionTint", 2)));
			await Assert.That(blocks[SurfaceBlockKind.Occlusion].Status).IsEqualTo(SurfaceBlockStatus.Default).Because("the diffuse color's own factors are not an occlusion");
			await Assert.That(blocks[SurfaceBlockKind.NormalTS].Status).IsEqualTo(SurfaceBlockStatus.Default);
			await Assert.That(extractor.MaterialFeature).IsEqualTo(0);
		}
	}

	[Test]
	public async Task UnlitColorAndEmissionAreSeparatedByTheirExposure()
	{
		SgExpressionFactory factory = new();
		ProgramEvaluation forward = GraphTestPrograms.Evaluate("""
			cbuffer UnityPerMaterial
			{
				float4 _BaseColor;
				float4 _Glow;
			};
			cbuffer ShaderVariablesGlobal
			{
				float _DeExposureMultiplier;
				float _ProbeExposureScale;
				int _OffScreenRendering;
			};
			Texture2D<float4> _ExposureTexture;
			float4 frag(float4 position : SV_POSITION) : SV_Target
			{
				float exposure = _ExposureTexture.Load(int3(0, 0, 0)).x * _ProbeExposureScale;
				float3 color = _BaseColor.rgb * _DeExposureMultiplier + _Glow.rgb * exposure;
				return float4(color, _OffScreenRendering != 0 ? 0 : 1);
			}
			""", "frag", "ps_5_0", factory);
		new HighDefinitionPipelineState(factory, new Dictionary<string, float[]>(StringComparer.Ordinal)).Apply(forward);
		GraphTargetSettings settings = Settings(GraphTargetKind.HighDefinitionUnlit);
		HighDefinitionPasses passes = new();
		passes.Surface = Pass("ForwardOnly", forward);

		Dictionary<SurfaceBlockKind, SurfaceBlock> blocks = new HighDefinitionSurfaceExtractor(factory, new SurfaceExtractor(factory, Textures, settings), settings)
			.Extract(GraphTargetKind.HighDefinitionUnlit, passes);

		using (Assert.Multiple())
		{
			await Assert.That(blocks[SurfaceBlockKind.BaseColor].Lanes![1]).IsSameReferenceAs(factory.Source(new SgSource(SgSourceKind.Property, "_BaseColor", 1)));
			await Assert.That(blocks[SurfaceBlockKind.Emission].Lanes![0]).IsSameReferenceAs(factory.Source(new SgSource(SgSourceKind.Property, "_Glow", 0)));
			await Assert.That(blocks[SurfaceBlockKind.Alpha].Status).IsEqualTo(SurfaceBlockStatus.Default);
			await Assert.That(blocks.ContainsKey(SurfaceBlockKind.Metallic)).IsFalse();
			await Assert.That(forward.GetOutput("SV_Target", 0)![3]!.IsConstant(1)).IsTrue().Because("off-screen rendering is resolved as off");
		}
	}

	[Test]
	public async Task TangentFrameScaledByTheNormalRenormalizationGivesTheTangentSpaceNormal()
	{
		SgExpressionFactory factory = new();
		ProgramEvaluation evaluation = GraphTestPrograms.Evaluate("""
			cbuffer UnityPerMaterial
			{
				float4 _Bump;
			};
			float4 frag(float4 position : SV_POSITION, float3 normal : TEXCOORD1, float4 tangent : TEXCOORD2) : SV_Target
			{
				float r = 1.0 / max(1.17549435e-38, length(normal));
				float3 b = cross(normal, tangent.xyz) * (tangent.w > 0.0 ? 1.0 : -1.0);
				float3 n = normalize(tangent.xyz * r * _Bump.x + b * r * _Bump.y + normal * r * _Bump.z);
				return float4(n, 1);
			}
			""", "frag", "ps_5_0", factory, new() { ["TEXCOORD1"] = SgSource.NormalWorld, ["TEXCOORD2"] = SgSource.TangentWorld });
		GraphTargetSettings settings = Settings(GraphTargetKind.HighDefinitionLit);

		SgExpression[]? normal = new SurfaceExtractor(factory, Textures, settings).FindTangentNormal(GraphTestPrograms.Target(evaluation)[..3]);

		using (Assert.Multiple())
		{
			await Assert.That(normal).IsNotNull();
			await Assert.That(normal![0]).IsSameReferenceAs(factory.Source(new SgSource(SgSourceKind.Property, "_Bump", 0)));
			await Assert.That(normal[2]).IsSameReferenceAs(factory.Source(new SgSource(SgSourceKind.Property, "_Bump", 2)));
		}
	}
}
