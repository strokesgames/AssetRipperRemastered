using AssetRipper.ShaderDecompiler.ShaderGraph.Expressions;
using AssetRipper.ShaderDecompiler.ShaderGraph.Graph;
using AssetRipper.ShaderDecompiler.ShaderGraph.Programs;
using AssetRipper.ShaderDecompiler.ShaderGraph.Properties;
using AssetRipper.ShaderDecompiler.ShaderGraph.Target;

namespace AssetRipper.Export.Tests.ShaderDecompiler.ShaderGraph;

/// <summary>
/// Tests for the symbolic evaluation of compiled programs and the nodes built from it. The programs are compiled with
/// d3dcompiler_47, so these tests skip off Windows.
/// </summary>
internal class ProgramInterpreterTests
{
	private const string SurfaceSource = """
		cbuffer UnityPerMaterial
		{
			float4 _BaseColor;
			float2 _Tiling;
			float2 _Offset;
			float4 _TintColor;
			float _TintAmount;
		};
		Texture2D _BaseMap;
		SamplerState sampler_BaseMap;
		float4 frag(float4 position : SV_POSITION, float4 uv : TEXCOORD0) : SV_Target
		{
			float4 color = _BaseMap.Sample(sampler_BaseMap, uv.xy * _Tiling + _Offset) * _BaseColor;
			return float4(lerp(color.rgb, _TintColor.rgb, _TintAmount), 1);
		}
		""";

	[Test]
	public async Task SampledColorLerpedTowardATintBecomesLerpMultiplySampleAndTilingNodes()
	{
		SgExpressionFactory factory = new();
		ProgramEvaluation evaluation = GraphTestPrograms.Evaluate(SurfaceSource, "frag", "ps_5_0", factory);
		SgExpression[] target = GraphTestPrograms.Target(evaluation);

		GraphDocument document = new("Test/Surface", "Test", new GraphTargetSettings());
		document.Properties.Add(new GraphProperty("_BaseMap", "Base Map", GraphPropertyType.Texture2D));
		document.Properties.Add(new GraphProperty("_BaseColor", "Base Color", GraphPropertyType.Color));
		document.Properties.Add(new GraphProperty("_Tiling", "Tiling", GraphPropertyType.Vector2));
		document.Properties.Add(new GraphProperty("_Offset", "Offset", GraphPropertyType.Vector2));
		document.Properties.Add(new GraphProperty("_TintColor", "Tint Color", GraphPropertyType.Color));
		document.Properties.Add(new GraphProperty("_TintAmount", "Tint Amount", GraphPropertyType.Slider));
		Vectorizer vectorizer = new(factory);
		NodeConverter converter = new(document, vectorizer);
		VectorExpression color = vectorizer.Vectorize(target[..3]);
		bool convertible = converter.CanConvert(color);
		converter.Convert(color);
		string[] types = [.. document.Nodes.Select(n => n.TypeName.Split('.')[^1])];
		GraphNode lerp = document.Nodes.Single(n => n.TypeName.EndsWith("LerpNode", StringComparison.Ordinal));
		GraphEdge t = document.Edges.Single(e => e.To == lerp && e.ToSlot == 2);

		using (Assert.Multiple())
		{
			await Assert.That(target[3].IsConstant(1)).IsTrue();
			await Assert.That(convertible).IsTrue();
			await Assert.That(types).Contains("LerpNode");
			await Assert.That(types).Contains("MultiplyNode");
			await Assert.That(types).Contains("SampleTexture2DNode");
			await Assert.That(types).Contains("TilingAndOffsetNode");
			await Assert.That(t.From.Property?.ReferenceName).IsEqualTo("_TintAmount");
		}
	}

	[Test]
	public async Task VertexOutputsAreRecognizedAsUvWorldPositionAndWorldNormal()
	{
		SgExpressionFactory factory = new();
		ProgramEvaluation evaluation = GraphTestPrograms.Evaluate("""
			cbuffer UnityPerDraw
			{
				float4x4 unity_ObjectToWorld;
				float4x4 unity_WorldToObject;
			};
			struct appdata
			{
				float3 position : POSITION;
				float3 normal : NORMAL;
				float4 uv : TEXCOORD0;
			};
			struct v2f
			{
				float4 position : SV_POSITION;
				float3 positionWS : TEXCOORD0;
				float3 normalWS : TEXCOORD1;
				float4 uv : TEXCOORD2;
			};
			v2f vert(appdata v)
			{
				v2f o;
				o.position = float4(v.position, 1);
				o.positionWS = mul(unity_ObjectToWorld, float4(v.position, 1)).xyz;
				o.normalWS = normalize(mul(v.normal, (float3x3)unity_WorldToObject));
				o.uv = v.uv;
				return o;
			}
			""", "vert", "vs_5_0", factory);

		SgSource Classify(int index, int component)
		{
			SgExpression?[] lanes = evaluation.GetOutput("TEXCOORD", index)!;
			SgExpression result = InterpolatorClassifier.Classify(lanes[component], component, $"TEXCOORD{index}", factory);
			return result.Source;
		}

		using (Assert.Multiple())
		{
			await Assert.That(Classify(0, 1)).IsEqualTo(new SgSource(SgSourceKind.Semantic, SgSource.PositionWorld, 1));
			await Assert.That(Classify(1, 2)).IsEqualTo(new SgSource(SgSourceKind.Semantic, SgSource.NormalWorld, 2));
			await Assert.That(Classify(2, 3)).IsEqualTo(new SgSource(SgSourceKind.Semantic, "UV0", 3));
		}
	}

	[Test]
	public async Task BranchesBecomeSelectsAndLoopsBecomeUnknown()
	{
		SgExpressionFactory factory = new();
		ProgramEvaluation evaluation = GraphTestPrograms.Evaluate("""
			cbuffer UnityPerMaterial
			{
				float _A;
				float _B;
				int _Count;
			};
			float4 frag(float4 position : SV_POSITION, float4 uv : TEXCOORD0) : SV_Target
			{
				float branch;
				[branch] if (uv.x > 0.5)
				{
					branch = _A * uv.y;
				}
				else
				{
					branch = _B;
				}
				float sum = 0;
				[loop] for (int i = 0; i < _Count; i++)
				{
					sum += uv.z;
				}
				return float4(branch, sum, 0, 1);
			}
			""", "frag", "ps_5_0", factory);
		SgExpression[] target = GraphTestPrograms.Target(evaluation);

		using (Assert.Multiple())
		{
			await Assert.That(target[0].Op).IsEqualTo(SgOp.Select);
			await Assert.That(SgExpressionQueries.HasUnknown(target[0])).IsFalse();
			await Assert.That(SgExpressionQueries.HasUnknown(target[1])).IsTrue();
		}
	}

	[Test]
	public async Task ClipWritesADiscardOfAlphaMinusThreshold()
	{
		SgExpressionFactory factory = new();
		ProgramEvaluation evaluation = GraphTestPrograms.Evaluate("""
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

		using (Assert.Multiple())
		{
			await Assert.That(evaluation.Discards.Count).IsEqualTo(1);
			await Assert.That(evaluation.Discards[0]?.Op).IsEqualTo(SgOp.Compare);
			await Assert.That(SgExpressionQueries.Reads(evaluation.Discards[0]!, SgSourceKind.Property, "_Cutoff")).IsTrue();
		}
	}
}
