using AssetRipper.ShaderDecompiler.ShaderGraph;
using AssetRipper.ShaderDecompiler.ShaderGraph.Expressions;
using AssetRipper.ShaderDecompiler.ShaderGraph.Graph;
using AssetRipper.ShaderDecompiler.ShaderGraph.Programs;
using AssetRipper.ShaderDecompiler.ShaderGraph.Properties;
using AssetRipper.ShaderDecompiler.ShaderGraph.Surface;
using AssetRipper.ShaderDecompiler.ShaderGraph.Target;
using AssetRipper.ShaderDecompiler.Validation;
using System.Text.Json;

namespace AssetRipper.Export.Tests.ShaderDecompiler.ShaderGraph;

/// <summary>
/// Tests for recognizing the Screen Position, Scene Depth and Scene Color inputs in compiled fragment programs.
/// </summary>
internal class ScreenInputRecognizerTests
{
	/// <summary>
	/// The screen inputs as a Universal graph of Shader Graph 17 computes them, followed by <paramref name="body"/>.
	/// </summary>
	private static string Program(string body)
	{
		return $$"""
			cbuffer UnityPerMaterial
			{
				float4 _Color;
				float4 _ObstructedColor;
			};
			float4 _ProjectionParams;
			float4 _ScaledScreenParams;
			float4 _RTHandleScale;
			float2 _GlobalMipBias;
			float4 _CameraDepthTexture_TexelSize;
			float4 _CameraOpaqueTexture_TexelSize;
			float4x4 unity_MatrixVP;
			Texture2D _CameraDepthTexture;
			SamplerState sampler_CameraDepthTexture;
			Texture2D _CameraOpaqueTexture;
			SamplerState sampler_CameraOpaqueTexture;
			float4 frag(float4 position : SV_POSITION, float3 positionWS : TEXCOORD0) : SV_Target
			{
				float2 pixel = float2(position.x, (_ProjectionParams.x < 0) ? (_ScaledScreenParams.y - position.y) : position.y);
				float2 ndc = pixel / _ScaledScreenParams.xy;
				ndc.y = 1.0f - ndc.y;
				float2 depthUv = min(ndc, 1.0f - 0.5f * _CameraDepthTexture_TexelSize.xy) * _RTHandleScale.xy;
				float sceneDepth = _CameraDepthTexture.SampleBias(sampler_CameraDepthTexture, depthUv, _GlobalMipBias.x).r;
				float2 colorUv = min(ndc, 1.0f - 0.5f * _CameraOpaqueTexture_TexelSize.xy) * _RTHandleScale.xy;
				float3 sceneColor = _CameraOpaqueTexture.SampleBias(sampler_CameraOpaqueTexture, colorUv, _GlobalMipBias.x).rgb;
				float4 clip = mul(unity_MatrixVP, float4(positionWS, 1));
				{{body}}
			}
			""";
	}

	private static SgExpression[] Evaluate(SgExpressionFactory factory, string body)
	{
		Dictionary<string, string> semantics = new(StringComparer.Ordinal);
		semantics.Add("SV_POSITION", SgSource.PixelPosition);
		semantics.Add("TEXCOORD0", SgSource.PositionWorld);
		ProgramEvaluation evaluation = GraphTestPrograms.Evaluate(Program(body), "frag", "ps_5_0", factory, semantics);
		GraphInputRecognizer.Apply(evaluation, factory);
		return GraphTestPrograms.Target(evaluation);
	}

	private static HashSet<SgSource> Leaves(IEnumerable<SgExpression> lanes)
	{
		return [.. lanes.SelectMany(SgExpressionQueries.Sources)];
	}

	[Test]
	public async Task DepthFadeComparisonReadsTheSceneDepthAndTheRawScreenPosition()
	{
		Skip.Unless(D3DShaderCompiler.IsAvailable, ShaderRoundTrip.Requirement);
		SgExpressionFactory factory = new();

		SgExpression[] target = Evaluate(factory, "return (clip.z / clip.w - sceneDepth < 0) ? _ObstructedColor : _Color;");
		HashSet<SgSource> leaves = Leaves(target);

		using (Assert.Multiple())
		{
			await Assert.That(leaves).Contains(new SgSource(SgSourceKind.Semantic, SgSource.SceneDepth, 0));
			await Assert.That(leaves).Contains(new SgSource(SgSourceKind.Semantic, SgSource.ScreenPositionRaw, 2));
			await Assert.That(leaves).Contains(new SgSource(SgSourceKind.Semantic, SgSource.ScreenPositionRaw, 3));
			await Assert.That(leaves.Where(s => s.Kind == SgSourceKind.Global)).IsEmpty();
			await Assert.That(leaves.Any(s => s.Name == SgSource.PixelPosition)).IsFalse();
		}
	}

	[Test]
	public async Task NormalizedAndPixelScreenPositionsAndTheSceneColorAreRecognized()
	{
		Skip.Unless(D3DShaderCompiler.IsAvailable, ShaderRoundTrip.Requirement);
		SgExpressionFactory factory = new();

		SgExpression[] target = Evaluate(factory, "return float4(ndc, sceneColor.g + pixel.x * 0.001, pixel.y * 0.001);");
		HashSet<SgSource> leaves = Leaves(target);

		using (Assert.Multiple())
		{
			await Assert.That(leaves).Contains(new SgSource(SgSourceKind.Semantic, SgSource.ScreenPosition, 0));
			await Assert.That(leaves).Contains(new SgSource(SgSourceKind.Semantic, SgSource.ScreenPosition, 1));
			await Assert.That(leaves).Contains(new SgSource(SgSourceKind.Semantic, SgSource.ScreenPixel, 0));
			await Assert.That(leaves).Contains(new SgSource(SgSourceKind.Semantic, SgSource.ScreenPixel, 1));
			await Assert.That(leaves).Contains(new SgSource(SgSourceKind.Semantic, SgSource.SceneColor, 1));
			await Assert.That(leaves.Where(s => s.Kind == SgSourceKind.Global)).IsEmpty();
		}
	}

	[Test]
	public async Task DepthSampledAtAnotherPositionIsNotTakenForTheSceneDepthNode()
	{
		Skip.Unless(D3DShaderCompiler.IsAvailable, ShaderRoundTrip.Requirement);
		SgExpressionFactory factory = new();

		SgExpression[] target = Evaluate(factory, "return _CameraDepthTexture.SampleBias(sampler_CameraDepthTexture, depthUv * 0.5, _GlobalMipBias.x).rrrr;");

		await Assert.That(Leaves(target).Any(s => s.Name == SgSource.SceneDepth)).IsFalse();
	}

	[Test]
	public async Task ScreenInputsBecomeScreenPositionAndSceneDepthNodes()
	{
		SgExpressionFactory factory = new();
		SgExpression Raw(int component)
		{
			return factory.Source(new SgSource(SgSourceKind.Semantic, SgSource.ScreenPositionRaw, component));
		}

		SgExpression depth = factory.Source(new SgSource(SgSourceKind.Semantic, SgSource.SceneDepth, 0));
		SgExpression behind = factory.Compare(SgCompare.Less, factory.Subtract(factory.Divide(Raw(2), Raw(3)), depth), factory.Constant(0), false);
		SgExpression[] lanes = [.. Enumerable.Range(0, 3).Select(c => factory.Select(behind,
			factory.Source(new SgSource(SgSourceKind.Property, "_ObstructedColor", c)),
			factory.Source(new SgSource(SgSourceKind.Property, "_Color", c))))];
		SurfaceBlock baseColor = new(SurfaceBlockKind.BaseColor);
		baseColor.SetRecovered(lanes, "test");
		GraphTargetSettings settings = new();
		settings.Kind = GraphTargetKind.UniversalUnlit;
		GraphDocument document = new("Tests/Screen", "Tests", settings);
		document.Properties.Add(new GraphProperty("_Color", "Color", GraphPropertyType.Color));
		document.Properties.Add(new GraphProperty("_ObstructedColor", "Obstructed Color", GraphPropertyType.Color));

		Dictionary<SurfaceBlockKind, SurfaceBlock> blocks = [];
		blocks.Add(SurfaceBlockKind.BaseColor, baseColor);

		List<ShaderGraphBlockReport> reports = new GraphAssembler(document, factory).Assemble(blocks, []);
		List<JsonElement> objects = ShaderGraphWriterTests.Parse(ShaderGraphJsonWriter.Write(document));
		JsonElement screenNode = objects.Single(o => o.GetProperty("m_Type").GetString() == "UnityEditor.ShaderGraph.ScreenPositionNode");
		JsonElement depthNode = objects.Single(o => o.GetProperty("m_Type").GetString() == "UnityEditor.ShaderGraph.SceneDepthNode");
		JsonElement uvSlot = objects.Single(o => o.GetProperty("m_Type").GetString() == "UnityEditor.ShaderGraph.ScreenPositionMaterialSlot");

		using (Assert.Multiple())
		{
			await Assert.That(reports.Single().Method).IsEqualTo(BlockReconstruction.Nodes);
			await Assert.That(screenNode.GetProperty("m_ScreenSpaceType").GetInt32()).IsEqualTo(1);
			await Assert.That(depthNode.GetProperty("m_DepthSamplingMode").GetInt32()).IsEqualTo(1);
			await Assert.That(uvSlot.GetProperty("m_ScreenSpaceType").GetInt32()).IsEqualTo(0);
			await Assert.That(uvSlot.GetProperty("m_Value").GetProperty("w").GetSingle()).IsEqualTo(0f);
		}
	}
}
