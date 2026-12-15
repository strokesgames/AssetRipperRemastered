using AssetRipper.ShaderDecompiler.Programs;
using AssetRipper.ShaderDecompiler.ShaderGraph;
using AssetRipper.ShaderDecompiler.ShaderGraph.Expressions;
using AssetRipper.ShaderDecompiler.ShaderGraph.Graph;
using AssetRipper.ShaderDecompiler.ShaderGraph.Programs;
using AssetRipper.ShaderDecompiler.ShaderGraph.Properties;
using AssetRipper.ShaderDecompiler.ShaderGraph.Surface;
using AssetRipper.ShaderDecompiler.ShaderGraph.Target;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader.GpuProgramType;
using TUnit.Assertions.Enums;

namespace AssetRipper.Export.Tests.ShaderDecompiler.ShaderGraph;

/// <summary>
/// Tests for reading the graph blocks out of the passes of a Universal graph.
/// </summary>
internal class SurfaceExtractorTests
{
	private static readonly HashSet<string> Textures = new(["_BaseMap", "_NormalMap"], StringComparer.Ordinal);

	private static GraphPassProgram Pass(string name, ProgramEvaluation? fragment, ProgramEvaluation? vertex = null)
	{
		return new GraphPassProgram(null!, name, name, ShaderKeywordSet.Empty, vertex, fragment);
	}

	[Test]
	public async Task ClipInTheDepthPassGivesAlphaThresholdAndTurnsAlphaClippingOn()
	{
		SgExpressionFactory factory = new();
		ProgramEvaluation depth = GraphTestPrograms.Evaluate("""
			cbuffer UnityPerMaterial
			{
				float4 _BaseColor;
				float _Cutoff;
			};
			Texture2D _BaseMap;
			SamplerState sampler_BaseMap;
			float4 frag(float4 position : SV_POSITION, float4 uv : TEXCOORD0) : SV_Target
			{
				clip(_BaseMap.Sample(sampler_BaseMap, uv.xy).a * _BaseColor.a - _Cutoff);
				return 0;
			}
			""", "frag", "ps_5_0", factory);
		GraphTargetSettings settings = new();
		GraphPassSet passes = new();
		passes.DepthOnly = Pass("DepthOnly", depth);

		Dictionary<SurfaceBlockKind, SurfaceBlock> blocks = new SurfaceExtractor(factory, Textures, settings).Extract(GraphTargetKind.UniversalUnlit, passes);
		SurfaceBlock alpha = blocks[SurfaceBlockKind.Alpha];
		SurfaceBlock threshold = blocks[SurfaceBlockKind.AlphaClipThreshold];

		using (Assert.Multiple())
		{
			await Assert.That(settings.AlphaClip).IsTrue();
			await Assert.That(alpha.Status).IsEqualTo(SurfaceBlockStatus.Recovered);
			await Assert.That(SgExpressionQueries.Reads(alpha.Lanes![0], SgSourceKind.Property, "_BaseColor")).IsTrue();
			await Assert.That(threshold.Lanes![0].Op).IsEqualTo(SgOp.Source);
			await Assert.That(threshold.Lanes[0].Source.Name).IsEqualTo("_Cutoff");
		}
	}

	[Test]
	public async Task ConstantSmoothnessAndMetallicAreSolvedFromFoldedLightingConstants()
	{
		SgExpressionFactory factory = new();
		SgExpression[] baseColor = [.. Enumerable.Range(0, 3).Select(c => factory.Source(new SgSource(SgSourceKind.Property, "_BaseColor", c)))];
		SgTexture probe = new("unity_SpecCube0", "samplerunity_SpecCube0", SgSampleKind.Level, 3, 4);
		SgExpression light = factory.Source(new SgSource(SgSourceKind.Global, "_MainLightColor", 0));
		SgExpression[] direction = [.. Enumerable.Range(0, 3).Select(c => factory.Source(new SgSource(SgSourceKind.Semantic, SgSource.NormalWorld, c)))];
		// Smoothness 0.55: perceptual roughness 0.45, mip 6 * 0.45 * (1.7 - 0.7 * 0.45) = 3.7395. Metallic 0: diffuse share 0.96.
		SgExpression reflection = factory.Sample(probe, 0, [.. direction, factory.Constant(3.7395f)]);
		SgExpression[] color = [.. baseColor.Select(c => factory.Add(factory.Multiply(c, factory.Constant(0.96f), light), reflection)), factory.Constant(1)];
		GraphPassSet passes = new();
		passes.Forward = Pass("Universal Forward", GraphTestPrograms.Synthetic(color));
		passes.Universal2D = Pass("Universal 2D", GraphTestPrograms.Synthetic([.. baseColor, factory.Constant(1)]));

		Dictionary<SurfaceBlockKind, SurfaceBlock> blocks = new SurfaceExtractor(factory, Textures, new GraphTargetSettings()).Extract(GraphTargetKind.UniversalLit, passes);

		using (Assert.Multiple())
		{
			await Assert.That(blocks[SurfaceBlockKind.Smoothness].Lanes![0].Value).IsEqualTo(0.55f).Within(1e-3f);
			await Assert.That(blocks[SurfaceBlockKind.Metallic].Lanes![0].Value).IsEqualTo(0f).Within(1e-4f);
			await Assert.That(blocks[SurfaceBlockKind.Emission].Status).IsEqualTo(SurfaceBlockStatus.Default);
			await Assert.That(blocks[SurfaceBlockKind.Occlusion].Status).IsEqualTo(SurfaceBlockStatus.NotRecovered);
		}
	}

	[Test]
	public async Task WithoutAUniversal2DPassTheBaseColorIsTheAlbedoOfTheDiffuseTerm()
	{
		SgExpressionFactory factory = new();
		SgTexture texture = new("_BaseMap", "sampler_BaseMap", SgSampleKind.Sample, 2, 2);
		SgExpression[] uv = [factory.Source(new SgSource(SgSourceKind.Semantic, SgSource.Uv0, 0)), factory.Source(new SgSource(SgSourceKind.Semantic, SgSource.Uv0, 1))];
		SgExpression ambient = factory.Source(new SgSource(SgSourceKind.Global, "unity_SHAr", 0));
		SgExpression light = factory.Source(new SgSource(SgSourceKind.Global, "_MainLightColor", 0));
		SgExpression[] albedo = [.. Enumerable.Range(0, 3).Select(c => factory.Multiply(factory.Sample(texture, c, uv), factory.Source(new SgSource(SgSourceKind.Property, "_BaseColor", c))))];
		// The products are flattened, so the albedo factors sit next to the lighting factors and the diffuse share.
		SgExpression[] color = [.. albedo.Select(a => factory.Add(factory.Multiply(ambient, a, factory.Constant(0.96f)), factory.Multiply(light, a, factory.Constant(0.96f)))), factory.Constant(1)];
		GraphPassSet passes = new();
		passes.Forward = Pass("Universal Forward", GraphTestPrograms.Synthetic(color));

		Dictionary<SurfaceBlockKind, SurfaceBlock> blocks = new SurfaceExtractor(factory, Textures, new GraphTargetSettings()).Extract(GraphTargetKind.UniversalLit, passes);

		using (Assert.Multiple())
		{
			await Assert.That(blocks[SurfaceBlockKind.BaseColor].Lanes![1]).IsSameReferenceAs(albedo[1]);
			await Assert.That(blocks[SurfaceBlockKind.Metallic].Lanes![0].Value).IsEqualTo(0f).Within(1e-4f);
		}
	}

	[Test]
	public async Task TermsWithoutLightingInTheForwardOutputAreEmission()
	{
		SgExpressionFactory factory = new();
		SgExpression light = factory.Source(new SgSource(SgSourceKind.Global, "_MainLightColor", 0));
		SgExpression[] color = [.. Enumerable.Range(0, 3).Select(c => factory.Add(light, factory.Source(new SgSource(SgSourceKind.Property, "_EmissionColor", c)))), factory.Constant(1)];
		GraphPassSet passes = new();
		passes.Forward = Pass("Universal Forward", GraphTestPrograms.Synthetic(color));

		SurfaceBlock emission = new SurfaceExtractor(factory, Textures, new GraphTargetSettings()).Extract(GraphTargetKind.UniversalLit, passes)[SurfaceBlockKind.Emission];

		using (Assert.Multiple())
		{
			await Assert.That(emission.Status).IsEqualTo(SurfaceBlockStatus.Recovered);
			await Assert.That(emission.Lanes![2].Source).IsEqualTo(new SgSource(SgSourceKind.Property, "_EmissionColor", 2));
		}
	}

	[Test]
	public async Task OcclusionIsTheClampThatScalesTheAmbientLightNotAnyClamp()
	{
		SgExpressionFactory factory = new();
		SgExpression occlusion = factory.Source(new SgSource(SgSourceKind.Property, "_Occlusion", 0));
		SgExpression ambient = factory.Source(new SgSource(SgSourceKind.Global, "unity_SHAr", 0));
		SgExpression other = factory.Source(new SgSource(SgSourceKind.Property, "_Other", 0));
		SgExpression light = factory.Source(new SgSource(SgSourceKind.Global, "_MainLightColor", 0));
		// min(other, 1) scales direct light only, like the clamp in a normal map unpack; min(occlusion, 1) scales the ambient light.
		SgExpression lane = factory.Add(
			factory.Multiply(light, factory.MinMax(false, other, factory.Constant(1))),
			factory.Multiply(ambient, factory.MinMax(false, occlusion, factory.Constant(1))));
		GraphPassSet passes = new();
		passes.Forward = Pass("Universal Forward", GraphTestPrograms.Synthetic([lane, lane, lane, factory.Constant(1)]));

		SurfaceBlock block = new SurfaceExtractor(factory, Textures, new GraphTargetSettings()).Extract(GraphTargetKind.UniversalLit, passes)[SurfaceBlockKind.Occlusion];

		using (Assert.Multiple())
		{
			await Assert.That(block.Status).IsEqualTo(SurfaceBlockStatus.Recovered);
			await Assert.That(block.Lanes![0]).IsSameReferenceAs(occlusion);
		}
	}

	[Test]
	public async Task NormalMapInTheTangentFrameBecomesANormalModeSampleNode()
	{
		SgExpressionFactory factory = new();
		Dictionary<string, string> semantics = new(StringComparer.Ordinal);
		semantics.Add("TEXCOORD0", SgSource.TangentWorld);
		semantics.Add("TEXCOORD1", SgSource.NormalWorld);
		semantics.Add("TEXCOORD2", SgSource.Uv0);
		ProgramEvaluation depthNormals = GraphTestPrograms.Evaluate("""
			Texture2D _NormalMap;
			SamplerState sampler_NormalMap;
			float4 frag(float4 position : SV_POSITION, float4 tangentWS : TEXCOORD0, float3 normalWS : TEXCOORD1, float4 uv : TEXCOORD2) : SV_Target
			{
				float4 packed = _NormalMap.Sample(sampler_NormalMap, uv.xy);
				packed.x *= packed.w;
				float2 xy = packed.xy * 2 - 1;
				float z = max(sqrt(1 - saturate(dot(xy, xy))), 1e-16);
				float handedness = tangentWS.w > 0 ? 1 : -1;
				float3 bitangent = handedness * cross(normalWS, tangentWS.xyz);
				return float4(normalize(tangentWS.xyz * xy.x + bitangent * xy.y + normalWS * z), 0);
			}
			""", "frag", "ps_5_0", factory, semantics);
		GraphPassSet passes = new();
		passes.DepthNormals = Pass("DepthNormals", depthNormals);
		GraphTargetSettings settings = new();
		settings.Kind = GraphTargetKind.UniversalLit;
		Dictionary<SurfaceBlockKind, SurfaceBlock> blocks = new SurfaceExtractor(factory, Textures, settings).Extract(GraphTargetKind.UniversalLit, passes);

		GraphDocument document = new("Test/Normal", "Test", settings);
		document.Properties.Add(new GraphProperty("_NormalMap", "Normal Map", GraphPropertyType.Texture2D));
		List<ShaderGraphBlockReport> reports = new GraphAssembler(document, factory).Assemble(blocks, []);
		ShaderGraphBlockReport normal = reports.Single(r => r.Block == SurfaceBlockKind.NormalTS);
		GraphNode sample = document.Nodes.Single(n => n.TypeName.EndsWith("SampleTexture2DNode", StringComparison.Ordinal));

		using (Assert.Multiple())
		{
			await Assert.That(blocks[SurfaceBlockKind.NormalTS].Status).IsEqualTo(SurfaceBlockStatus.Recovered);
			await Assert.That(normal.Method).IsEqualTo(BlockReconstruction.Nodes);
			await Assert.That(sample.Fields.Single(f => f.Key == "m_TextureType").Value).IsEqualTo(1);
		}
	}

	/// <summary>
	/// A forward vertex program whose world normal is <paramref name="normalOS"/> (an HLSL float3 expression of the
	/// <c>normalOS</c> attribute) transformed as URP transforms normals, plus <paramref name="extra"/> output lines.
	/// </summary>
	private static ProgramEvaluation NormalVertexProgram(SgExpressionFactory factory, string normalOS, string extra = "")
	{
		return GraphTestPrograms.Evaluate($$"""
			cbuffer UnityPerDraw
			{
				float4x4 unity_ObjectToWorld;
				float4x4 unity_WorldToObject;
			};
			cbuffer UnityPerFrame
			{
				float4x4 unity_MatrixVP;
			};
			struct v2f
			{
				float4 position : SV_POSITION;
				float3 normalWS : TEXCOORD0;
				float3 extraWS : TEXCOORD1;
			};
			v2f vert(float3 positionOS : POSITION, float3 normalOS : NORMAL)
			{
				v2f o;
				o.position = mul(unity_MatrixVP, mul(unity_ObjectToWorld, float4(positionOS, 1)));
				o.normalWS = normalize(mul({{normalOS}}, (float3x3)unity_WorldToObject));
				o.extraWS = 0;
				{{extra}}
				return o;
			}
			""", "vert", "vs_5_0", factory);
	}

	[Test]
	public async Task ConstantVertexNormalIsReadFromItsTransformInsteadOfAssumed()
	{
		SgExpressionFactory factory = new();
		GraphPassSet passes = new();
		passes.Forward = Pass("Universal Forward", null, NormalVertexProgram(factory, "float3(0, 1, 0)"));

		SurfaceBlock normal = new SurfaceExtractor(factory, Textures, new GraphTargetSettings()).Extract(GraphTargetKind.UniversalUnlit, passes)[SurfaceBlockKind.VertexNormal];

		using (Assert.Multiple())
		{
			await Assert.That(normal.Status).IsEqualTo(SurfaceBlockStatus.Recovered);
			await Assert.That(normal.Lanes!.Select(l => l.Op == SgOp.Constant ? l.Value : float.NaN)).IsEquivalentTo([0f, 1f, 0f], CollectionOrdering.Matching);
		}
	}

	[Test]
	public async Task MeshNormalWithAComponentFoldedToZeroIsStillRead()
	{
		SgExpressionFactory factory = new();
		GraphPassSet passes = new();
		passes.Forward = Pass("Universal Forward", null, NormalVertexProgram(factory, "float3(normalOS.x, 0, normalOS.z)"));

		SurfaceBlock normal = new SurfaceExtractor(factory, Textures, new GraphTargetSettings()).Extract(GraphTargetKind.UniversalUnlit, passes)[SurfaceBlockKind.VertexNormal];

		using (Assert.Multiple())
		{
			await Assert.That(normal.Status).IsEqualTo(SurfaceBlockStatus.Recovered);
			await Assert.That(normal.Lanes![0].Source).IsEqualTo(new SgSource(SgSourceKind.Semantic, SgSource.NormalObject, 0));
			await Assert.That(normal.Lanes[1].IsConstant(0)).IsTrue();
		}
	}

	[Test]
	public async Task TransformedDirectionThatCannotBeToldApartIsNotRecoveredInsteadOfAssumed()
	{
		SgExpressionFactory factory = new();
		GraphPassSet passes = new();
		passes.Forward = Pass("Universal Forward", null, NormalVertexProgram(factory, "float3(0, 1, 0)", "o.extraWS = normalize(mul(float3(1, 0, 0), (float3x3)unity_WorldToObject));"));

		SurfaceBlock normal = new SurfaceExtractor(factory, Textures, new GraphTargetSettings()).Extract(GraphTargetKind.UniversalUnlit, passes)[SurfaceBlockKind.VertexNormal];

		using (Assert.Multiple())
		{
			await Assert.That(normal.Status).IsEqualTo(SurfaceBlockStatus.NotRecovered);
			await Assert.That(normal.Notes.Single()).Contains("transforms 2 directions that do not read the mesh NORMAL");
		}
	}

	[Test]
	public async Task VertexDirectionIsAssumedOnlyWhenNoProgramOutputsOne()
	{
		SgExpressionFactory factory = new();
		ProgramEvaluation vertex = GraphTestPrograms.Evaluate("""
			cbuffer UnityPerDraw
			{
				float4x4 unity_ObjectToWorld;
			};
			cbuffer UnityPerFrame
			{
				float4x4 unity_MatrixVP;
			};
			struct v2f
			{
				float4 position : SV_POSITION;
				float4 uv : TEXCOORD0;
			};
			v2f vert(float3 positionOS : POSITION, float4 uv : TEXCOORD0)
			{
				v2f o;
				o.position = mul(unity_MatrixVP, mul(unity_ObjectToWorld, float4(positionOS, 1)));
				o.uv = uv;
				return o;
			}
			""", "vert", "vs_5_0", factory);
		GraphPassSet passes = new();
		passes.Forward = Pass("Universal Forward", null, vertex);

		Dictionary<SurfaceBlockKind, SurfaceBlock> blocks = new SurfaceExtractor(factory, Textures, new GraphTargetSettings()).Extract(GraphTargetKind.UniversalUnlit, passes);

		using (Assert.Multiple())
		{
			await Assert.That(blocks[SurfaceBlockKind.VertexNormal].Status).IsEqualTo(SurfaceBlockStatus.Default);
			await Assert.That(blocks[SurfaceBlockKind.VertexTangent].Status).IsEqualTo(SurfaceBlockStatus.Default);
		}
	}

	private static ProgramEvaluation ClipProgram(SgExpressionFactory factory)
	{
		return GraphTestPrograms.Evaluate("""
			cbuffer UnityPerMaterial
			{
				float4 _BaseColor;
				float _Cutoff;
			};
			Texture2D _BaseMap;
			SamplerState sampler_BaseMap;
			float4 frag(float4 position : SV_POSITION, float4 uv : TEXCOORD0) : SV_Target
			{
				clip(_BaseMap.Sample(sampler_BaseMap, uv.xy).a * _BaseColor.a - _Cutoff);
				return 0;
			}
			""", "frag", "ps_5_0", factory);
	}

	[Test]
	public async Task WithMaterialOverrideTheClipVariantGivesAlphaAndThresholdWithoutTurningClippingOn()
	{
		SgExpressionFactory factory = new();
		GraphTargetSettings settings = new();
		settings.AllowMaterialOverride = true;
		GraphPassSet passes = new();
		passes.DepthOnly = Pass("DepthOnly", GraphTestPrograms.Synthetic([factory.Constant(0), factory.Constant(0), factory.Constant(0), factory.Constant(0)]));
		passes.AlphaClipVariant = Pass("DepthOnly", ClipProgram(factory));

		Dictionary<SurfaceBlockKind, SurfaceBlock> blocks = new SurfaceExtractor(factory, Textures, settings).Extract(GraphTargetKind.UniversalUnlit, passes);

		using (Assert.Multiple())
		{
			await Assert.That(blocks[SurfaceBlockKind.Alpha].Status).IsEqualTo(SurfaceBlockStatus.Recovered);
			await Assert.That(blocks[SurfaceBlockKind.AlphaClipThreshold].Lanes![0].Source.Name).IsEqualTo("_Cutoff");
			await Assert.That(settings.AlphaClip).IsFalse().Because("materials turn clipping on; the graph's default stays off");
		}
	}

	[Test]
	public async Task WithMaterialOverrideAlphaBlocksNoVariantShowsAreNotRecoveredInsteadOfDropped()
	{
		SgExpressionFactory factory = new();
		GraphTargetSettings overridable = new();
		overridable.AllowMaterialOverride = true;
		GraphTargetSettings fixedState = new();
		GraphPassSet passes = new();
		passes.Forward = Pass("Universal Forward", GraphTestPrograms.Synthetic([factory.Constant(1), factory.Constant(1), factory.Constant(1), factory.Constant(1)]));

		Dictionary<SurfaceBlockKind, SurfaceBlock> kept = new SurfaceExtractor(factory, Textures, overridable).Extract(GraphTargetKind.UniversalUnlit, passes);
		Dictionary<SurfaceBlockKind, SurfaceBlock> dropped = new SurfaceExtractor(factory, Textures, fixedState).Extract(GraphTargetKind.UniversalUnlit, passes);

		using (Assert.Multiple())
		{
			await Assert.That(kept[SurfaceBlockKind.Alpha].Status).IsEqualTo(SurfaceBlockStatus.NotRecovered);
			await Assert.That(kept[SurfaceBlockKind.AlphaClipThreshold].Status).IsEqualTo(SurfaceBlockStatus.NotRecovered);
			await Assert.That(kept[SurfaceBlockKind.Alpha].Notes).Contains("Allow Material Override keeps this block, but no variant in the build clips or blends with it, so its value could not be read.");
			await Assert.That(dropped.ContainsKey(SurfaceBlockKind.Alpha)).IsFalse().Because("an opaque graph without clipping and without overrides has no alpha blocks");
			await Assert.That(dropped.ContainsKey(SurfaceBlockKind.AlphaClipThreshold)).IsFalse();
		}
	}

	[Test]
	public async Task VariantWithMoreOfThePreferredKeywordsIsChosen()
	{
		ShaderPassVariant plain = Variant();
		ShaderPassVariant clipped = Variant("_ALPHATEST_ON");
		ShaderPassVariant transparent = Variant("_SURFACE_TYPE_TRANSPARENT");
		ShaderPassVariant both = Variant("_ALPHATEST_ON", "_SURFACE_TYPE_TRANSPARENT");
		ShaderPassVariant[] variants = [both, transparent, clipped, plain];

		using (Assert.Multiple())
		{
			await Assert.That(GraphProgramLoader.Choose(variants, [])).IsSameReferenceAs(plain);
			await Assert.That(GraphProgramLoader.Choose(variants, ["_SURFACE_TYPE_TRANSPARENT"])).IsSameReferenceAs(transparent);
			await Assert.That(GraphProgramLoader.Choose([clipped, transparent, plain], ["_ALPHATEST_ON", "_SURFACE_TYPE_TRANSPARENT"])).IsNotSameReferenceAs(plain)
				.Because("a variant with one of two preferred keywords beats one with none");
			await Assert.That(GraphProgramLoader.Choose(variants, ["_ALPHATEST_ON", "_SURFACE_TYPE_TRANSPARENT"])).IsSameReferenceAs(both);
		}
	}

	private static ShaderPassVariant Variant(params string[] keywords)
	{
		ShaderPassVariant variant = new(new ShaderKeywordSet(keywords));
		variant.SetStage(new ShaderSubProgramReference(ShaderType.Fragment, ShaderGpuProgramType.DX11PixelSM50, 0, null, 0, null));
		return variant;
	}
}
