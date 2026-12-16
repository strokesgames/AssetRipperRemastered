using AssetRipper.ShaderDecompiler.Programs;
using AssetRipper.ShaderDecompiler.ShaderGraph;
using AssetRipper.ShaderDecompiler.ShaderGraph.Expressions;
using AssetRipper.ShaderDecompiler.ShaderGraph.HighDefinition;
using AssetRipper.ShaderDecompiler.ShaderGraph.Programs;
using AssetRipper.ShaderDecompiler.ShaderGraph.Surface;
using AssetRipper.ShaderDecompiler.ShaderGraph.Target;

namespace AssetRipper.Export.Tests.ShaderDecompiler.ShaderGraph;

/// <summary>
/// Tests for reading a transparent High Definition Unlit graph, whose ForwardOnly pass multiplies the color by the alpha for
/// alpha and additive blending (HDRP's <c>ApplyBlendMode</c>).
/// </summary>
internal class HighDefinitionUnlitTransparencyTests
{
	/// <summary>
	/// Extracts the blocks of a transparent Unlit graph with alpha blending whose ForwardOnly pass computes
	/// <paramref name="alphaLine"/> and returns <paramref name="returnLine"/>.
	/// </summary>
	private static Dictionary<SurfaceBlockKind, SurfaceBlock> Extract(SgExpressionFactory factory, string alphaLine, string returnLine)
	{
		ProgramEvaluation forward = GraphTestPrograms.Evaluate($$"""
			cbuffer UnityPerMaterial
			{
				float4 _BaseColor;
			};
			cbuffer ShaderVariablesGlobal
			{
				float _DeExposureMultiplier;
			};
			Texture2D _BaseMap;
			SamplerState sampler_BaseMap;
			float4 frag(float4 position : SV_POSITION, float4 uv : TEXCOORD0) : SV_Target
			{
				float4 t = _BaseMap.Sample(sampler_BaseMap, uv.xy);
				{{alphaLine}}
				float3 color = t.rgb * _BaseColor.rgb * _DeExposureMultiplier;
				{{returnLine}}
			}
			""", "frag", "ps_5_0", factory);
		new HighDefinitionPipelineState(factory, new Dictionary<string, float[]>(StringComparer.Ordinal)).Apply(forward);
		GraphTargetSettings settings = new();
		settings.Kind = GraphTargetKind.HighDefinitionUnlit;
		settings.SurfaceType = 1;
		settings.HighDefinition = new HighDefinitionTargetSettings();
		settings.HighDefinition.SurfaceType = 1;
		settings.HighDefinition.BlendMode = 0;
		HighDefinitionPasses passes = new();
		passes.Surface = new GraphPassProgram(null!, "ForwardOnly", "ForwardOnly", ShaderKeywordSet.Empty, null, forward);
		HashSet<string> textures = new(["_BaseMap"], StringComparer.Ordinal);
		return new HighDefinitionSurfaceExtractor(factory, new SurfaceExtractor(factory, textures, settings), settings)
			.Extract(GraphTargetKind.HighDefinitionUnlit, passes);
	}

	private static bool ReadsAlpha(SgExpression value)
	{
		return SgExpressionQueries.Nodes([value]).Any(n => (n.Op == SgOp.Sample && n.Channel == 3)
			|| (n.Op == SgOp.Source && n.Source.Name == "_BaseColor" && n.Source.Component == 3));
	}

	[Test]
	public async Task CompoundAlphaIsRemovedFromTheColor()
	{
		SgExpressionFactory factory = new();
		Dictionary<SurfaceBlockKind, SurfaceBlock> blocks = Extract(factory, "float alpha = t.a * _BaseColor.a;", "return float4(color * alpha, alpha);");
		SurfaceBlock baseColor = blocks[SurfaceBlockKind.BaseColor];

		using (Assert.Multiple())
		{
			await Assert.That(baseColor.Status).IsEqualTo(SurfaceBlockStatus.Recovered);
			for (int lane = 0; lane < 3; lane++)
			{
				await Assert.That(ReadsAlpha(baseColor.Lanes![lane])).IsFalse().Because(baseColor.Lanes[lane].ToString());
				await Assert.That(SgExpressionQueries.Reads(baseColor.Lanes[lane], SgSourceKind.Property, "_BaseColor")).IsTrue();
			}
			await Assert.That(ReadsAlpha(blocks[SurfaceBlockKind.Alpha].Lanes![0])).IsTrue();
		}
	}

	[Test]
	public async Task ConstantAlphaIsDividedOutOfTheColor()
	{
		SgExpressionFactory factory = new();
		Dictionary<SurfaceBlockKind, SurfaceBlock> blocks = Extract(factory, "float alpha = 0.5;", "return float4(color * alpha, alpha);");
		SurfaceBlock baseColor = blocks[SurfaceBlockKind.BaseColor];

		using (Assert.Multiple())
		{
			await Assert.That(baseColor.Status).IsEqualTo(SurfaceBlockStatus.Recovered);
			for (int lane = 0; lane < 3; lane++)
			{
				await Assert.That(SgExpressionQueries.Nodes([baseColor.Lanes![lane]]).Any(n => n.Op == SgOp.Constant)).IsFalse().Because(baseColor.Lanes[lane].ToString());
			}
			await Assert.That(blocks[SurfaceBlockKind.Alpha].Lanes![0].IsConstant(0.5f)).IsTrue();
		}
	}

	[Test]
	public async Task ColorThatIsNotAMultipleOfTheAlphaIsNotRecovered()
	{
		SgExpressionFactory factory = new();
		Dictionary<SurfaceBlockKind, SurfaceBlock> blocks = Extract(factory, "float alpha = t.a * _BaseColor.a;", "return float4(color, alpha);");

		using (Assert.Multiple())
		{
			await Assert.That(blocks[SurfaceBlockKind.BaseColor].Status).IsEqualTo(SurfaceBlockStatus.NotRecovered);
			await Assert.That(blocks[SurfaceBlockKind.Emission].Status).IsEqualTo(SurfaceBlockStatus.NotRecovered);
			await Assert.That(blocks[SurfaceBlockKind.Alpha].Status).IsEqualTo(SurfaceBlockStatus.Recovered);
		}
	}
}
