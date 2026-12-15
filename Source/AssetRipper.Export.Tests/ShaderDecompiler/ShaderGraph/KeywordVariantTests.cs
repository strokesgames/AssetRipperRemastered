using AssetRipper.ShaderDecompiler.Programs;
using AssetRipper.ShaderDecompiler.ShaderGraph;
using AssetRipper.ShaderDecompiler.ShaderGraph.Expressions;
using AssetRipper.ShaderDecompiler.ShaderGraph.Graph;
using AssetRipper.ShaderDecompiler.ShaderGraph.Programs;
using AssetRipper.ShaderDecompiler.ShaderGraph.Properties;
using AssetRipper.ShaderDecompiler.ShaderGraph.Surface;
using AssetRipper.ShaderDecompiler.ShaderGraph.Target;
using AssetRipper.ShaderDecompiler.Validation;
using System.Text;
using System.Text.Json;

namespace AssetRipper.Export.Tests.ShaderDecompiler.ShaderGraph;

/// <summary>
/// Tests for merging the variants of a graph's boolean keywords into Keyword nodes.
/// </summary>
internal class KeywordVariantTests
{
	private const string Keyword = "_USE_TINT";

	private static SgExpression Property(SgExpressionFactory factory, string name, int component)
	{
		return factory.Source(new SgSource(SgSourceKind.Property, name, component));
	}

	private static Dictionary<SurfaceBlockKind, SurfaceBlock> Blocks(SurfaceBlockKind kind, SgExpression[] lanes)
	{
		SurfaceBlock block = new(kind);
		block.SetRecovered(lanes, "test");
		Dictionary<SurfaceBlockKind, SurfaceBlock> blocks = [];
		blocks.Add(kind, block);
		return blocks;
	}

	private static Dictionary<SurfaceBlockKind, SurfaceBlock> ColorAndAlpha(SgExpression[] color, SgExpression alpha)
	{
		Dictionary<SurfaceBlockKind, SurfaceBlock> blocks = Blocks(SurfaceBlockKind.BaseColor, color);
		SurfaceBlock block = new(SurfaceBlockKind.Alpha);
		block.SetRecovered([alpha], "test");
		blocks.Add(SurfaceBlockKind.Alpha, block);
		return blocks;
	}

	private static GraphPassProgram Pass(params string[] keywords)
	{
		return new GraphPassProgram(null!, "Universal Forward", "UniversalForward", new ShaderKeywordSet(keywords), null, null);
	}

	private static GraphDocument CreateDocument()
	{
		GraphTargetSettings settings = new();
		settings.Kind = GraphTargetKind.UniversalUnlit;
		GraphDocument document = new("Tests/Keyword", "Tests", settings);
		document.Properties.Add(new GraphProperty("_BaseColor", "Base Color", GraphPropertyType.Color));
		document.Properties.Add(new GraphProperty("_TintColor", "Tint Color", GraphPropertyType.Color));
		document.Properties.Add(new GraphProperty("_BaseMap", "Base Map", GraphPropertyType.Texture2D));
		document.Keywords.Add(new GraphKeyword(Keyword, "Use Tint", false, false, false));
		return document;
	}

	[Test]
	public async Task LanesTheKeywordChangesBecomeSelectsOnTheKeyword()
	{
		SgExpressionFactory factory = new();
		SgExpression[] off = [Property(factory, "_BaseColor", 0), Property(factory, "_BaseColor", 1), factory.Constant(0)];
		SgExpression[] on = [Property(factory, "_TintColor", 0), Property(factory, "_BaseColor", 1), factory.Constant(0)];
		Dictionary<SurfaceBlockKind, SurfaceBlock> blocks = Blocks(SurfaceBlockKind.BaseColor, off);

		List<SurfaceBlockKind> changed = new KeywordVariantMerger(factory, blocks).Merge(Blocks(SurfaceBlockKind.BaseColor, on), Keyword);
		SgExpression[] merged = blocks[SurfaceBlockKind.BaseColor].Lanes!;

		using (Assert.Multiple())
		{
			await Assert.That(changed).IsEquivalentTo([SurfaceBlockKind.BaseColor]);
			await Assert.That(merged[0].Op).IsEqualTo(SgOp.Select);
			await Assert.That(merged[0].Children[0].Source).IsEqualTo(new SgSource(SgSourceKind.Keyword, Keyword, 0));
			await Assert.That(merged[0].Children[1]).IsSameReferenceAs(on[0]);
			await Assert.That(merged[1]).IsSameReferenceAs(off[1]).Because("a lane the keyword does not change stays as it is");
		}
	}

	[Test]
	public async Task BlockTheKeywordDoesNotChangeIsLeftAlone()
	{
		SgExpressionFactory factory = new();
		SgExpression[] lanes = [Property(factory, "_BaseColor", 0), Property(factory, "_BaseColor", 1), Property(factory, "_BaseColor", 2)];
		Dictionary<SurfaceBlockKind, SurfaceBlock> blocks = Blocks(SurfaceBlockKind.BaseColor, lanes);

		List<SurfaceBlockKind> changed = new KeywordVariantMerger(factory, blocks).Merge(Blocks(SurfaceBlockKind.BaseColor, lanes), Keyword);

		using (Assert.Multiple())
		{
			await Assert.That(changed).IsEmpty();
			await Assert.That(blocks[SurfaceBlockKind.BaseColor].Notes).IsEmpty();
		}
	}

	[Test]
	public async Task EachKeywordWrapsOnlyTheLanesItsOwnVariantChanges()
	{
		SgExpressionFactory factory = new();
		SgExpression keywordA = factory.Source(new SgSource(SgSourceKind.Keyword, "_A", 0));
		SgExpression[] color = [Property(factory, "_BaseColor", 0), Property(factory, "_BaseColor", 1), Property(factory, "_BaseColor", 2)];
		SgExpression[] tinted = [Property(factory, "_TintColor", 0), color[1], color[2]];
		SgExpression alpha = Property(factory, "_Alpha", 0);
		SgExpression alphaB = Property(factory, "_AlphaB", 0);
		Dictionary<SurfaceBlockKind, SurfaceBlock> blocks = ColorAndAlpha(color, alpha);
		KeywordVariantMerger merger = new(factory, blocks);

		List<SurfaceBlockKind> changedA = merger.Merge(ColorAndAlpha(tinted, alpha), "_A");
		List<SurfaceBlockKind> changedB = merger.Merge(ColorAndAlpha(color, alphaB), "_B");
		List<SurfaceBlockKind> changedC = merger.Merge(ColorAndAlpha(color, alpha), "_C");
		SgExpression[] mergedColor = blocks[SurfaceBlockKind.BaseColor].Lanes!;
		SgExpression mergedAlpha = blocks[SurfaceBlockKind.Alpha].Lanes!.Single();

		using (Assert.Multiple())
		{
			await Assert.That(changedA).IsEquivalentTo([SurfaceBlockKind.BaseColor]);
			await Assert.That(changedB).IsEquivalentTo([SurfaceBlockKind.Alpha]).Because("the second keyword is compared with the lanes without any keyword, not with the first keyword's selects");
			await Assert.That(changedC).IsEmpty();
			await Assert.That(mergedColor[0]).IsSameReferenceAs(factory.Select(keywordA, tinted[0], color[0])).Because("turning on another keyword must not cancel the first one");
			await Assert.That(mergedColor[1]).IsSameReferenceAs(color[1]);
			await Assert.That(mergedAlpha).IsSameReferenceAs(factory.Select(factory.Source(new SgSource(SgSourceKind.Keyword, "_B", 0)), alphaB, alpha));
			await Assert.That(blocks[SurfaceBlockKind.BaseColor].Notes.Count).IsEqualTo(1);
			await Assert.That(blocks[SurfaceBlockKind.BaseColor].Notes.Single()).Contains("_A");
			await Assert.That(blocks[SurfaceBlockKind.Alpha].Notes.Single()).Contains("_B");
		}
	}

	[Test]
	public async Task KeywordMergedLastWinsALaneBothKeywordsChange()
	{
		SgExpressionFactory factory = new();
		SgExpression keywordA = factory.Source(new SgSource(SgSourceKind.Keyword, "_A", 0));
		SgExpression keywordB = factory.Source(new SgSource(SgSourceKind.Keyword, "_B", 0));
		SgExpression[] off = [Property(factory, "_BaseColor", 0), Property(factory, "_BaseColor", 1), Property(factory, "_BaseColor", 2)];
		SgExpression[] onA = [Property(factory, "_TintColor", 0), off[1], off[2]];
		SgExpression[] onB = [Property(factory, "_OtherColor", 0), off[1], off[2]];
		Dictionary<SurfaceBlockKind, SurfaceBlock> blocks = Blocks(SurfaceBlockKind.BaseColor, off);
		KeywordVariantMerger merger = new(factory, blocks);

		merger.Merge(Blocks(SurfaceBlockKind.BaseColor, onA), "_A");
		List<SurfaceBlockKind> changedB = merger.Merge(Blocks(SurfaceBlockKind.BaseColor, onB), "_B");
		SgExpression lane = blocks[SurfaceBlockKind.BaseColor].Lanes![0];

		using (Assert.Multiple())
		{
			await Assert.That(changedB).IsEquivalentTo([SurfaceBlockKind.BaseColor]);
			await Assert.That(lane).IsSameReferenceAs(factory.Select(keywordB, onB[0], factory.Select(keywordA, onA[0], off[0])));
		}
	}

	[Test]
	public async Task OnlyAVariantWithExactlyTheKeywordMoreIsTheKeywordsVariant()
	{
		using (Assert.Multiple())
		{
			await Assert.That(KeywordVariantMerger.IsKeywordVariant(Pass("_ADDITIONAL_LIGHTS"), Pass("_ADDITIONAL_LIGHTS", Keyword), Keyword)).IsTrue();
			await Assert.That(KeywordVariantMerger.IsKeywordVariant(Pass("_ADDITIONAL_LIGHTS"), Pass(Keyword), Keyword)).IsFalse();
			await Assert.That(KeywordVariantMerger.IsKeywordVariant(Pass(), Pass("FOG_EXP2", Keyword), Keyword)).IsFalse();
			await Assert.That(KeywordVariantMerger.IsKeywordVariant(Pass(Keyword), Pass(Keyword), Keyword)).IsFalse();
		}
	}

	[Test]
	public async Task KeywordSelectBecomesAKeywordNodeThatReferencesTheBlackboardKeyword()
	{
		SgExpressionFactory factory = new();
		SgExpression keyword = factory.Source(new SgSource(SgSourceKind.Keyword, Keyword, 0));
		SgExpression[] lanes = [.. Enumerable.Range(0, 3).Select(c => factory.Select(keyword, Property(factory, "_TintColor", c), Property(factory, "_BaseColor", c)))];
		GraphDocument document = CreateDocument();

		List<ShaderGraphBlockReport> reports = new GraphAssembler(document, factory).Assemble(Blocks(SurfaceBlockKind.BaseColor, lanes), []);
		List<JsonElement> objects = ShaderGraphWriterTests.Parse(ShaderGraphJsonWriter.Write(document));
		JsonElement node = objects.Single(o => o.GetProperty("m_Type").GetString() == "UnityEditor.ShaderGraph.KeywordNode");
		JsonElement blackboardKeyword = objects.Single(o => o.GetProperty("m_Type").GetString() == "UnityEditor.ShaderGraph.ShaderKeyword");

		using (Assert.Multiple())
		{
			await Assert.That(reports.Single().Method).IsEqualTo(BlockReconstruction.Nodes);
			await Assert.That(node.GetProperty("m_Keyword").GetProperty("m_Id").GetString()).IsEqualTo(blackboardKeyword.GetProperty("m_ObjectId").GetString());
			await Assert.That(document.Edges.Count(e => e.To.Keyword is not null)).IsEqualTo(2);
		}
	}

	[Test]
	public async Task KeywordSelectInCodeIsSetByThePreprocessorAndCompiles()
	{
		SgExpressionFactory factory = new();
		SgExpression keyword = factory.Source(new SgSource(SgSourceKind.Keyword, Keyword, 0));
		// The gradients have no node, so the sample is code, and with it the keyword select in its coordinates.
		SgTexture texture = new("_BaseMap", "sampler_BaseMap", SgSampleKind.Gradient, 2, 2);
		SgExpression u = factory.Source(new SgSource(SgSourceKind.Semantic, SgSource.Uv0, 0));
		SgExpression v = factory.Source(new SgSource(SgSourceKind.Semantic, SgSource.Uv0, 1));
		SgExpression[] arguments = [factory.Select(keyword, u, v), v, factory.Constant(0.01f), factory.Constant(0), factory.Constant(0), factory.Constant(0.01f)];
		SgExpression[] lanes = [.. Enumerable.Range(0, 3).Select(c => factory.Sample(texture, c, arguments))];
		GraphDocument document = CreateDocument();
		GraphAssembler assembler = new(document, factory);
		assembler.Assemble(Blocks(SurfaceBlockKind.BaseColor, lanes), []);
		GraphNode function = document.Nodes.Single(n => n.TypeName.EndsWith("CustomFunctionNode", StringComparison.Ordinal));

		await Assert.That(assembler.SurfaceCode).Contains($"#if defined({Keyword})");

		Skip.Unless(D3DShaderCompiler.IsAvailable, ShaderRoundTrip.Requirement);
		foreach (bool on in (bool[])[true, false])
		{
			StringBuilder source = new();
			if (on)
			{
				source.Append($"#define {Keyword}\n");
			}
			source.Append("struct UnityTexture2D { Texture2D tex; SamplerState samplerstate; };\n");
			source.Append("#define SAMPLE_TEXTURE2D_GRAD(t, s, uv, dx, dy) t.SampleGrad(s, uv, dx, dy)\n");
			IEnumerable<string> parameters = function.Slots.Select(s => (s.IsOutput ? "out " : string.Empty) + s.Type switch
			{
				GraphSlotType.Texture2DInput => "UnityTexture2D",
				GraphSlotType.Vector1 => "float",
				GraphSlotType.Vector2 => "float2",
				GraphSlotType.Vector3 => "float3",
				_ => "float4",
			} + " " + s.ShaderOutputName);
			source.Append($"void RecoveredSurface_float({string.Join(", ", parameters)})\n{{\n{assembler.SurfaceCode}\n}}\n");
			source.Append("Texture2D _T; SamplerState _S;\n");
			source.Append("float4 main(float4 uv : TEXCOORD0) : SV_Target { UnityTexture2D t; t.tex = _T; t.samplerstate = _S; float3 c; ");
			source.Append($"RecoveredSurface_float({string.Join(", ", function.Slots.Where(s => !s.IsOutput).Select(s => s.Type == GraphSlotType.Texture2DInput ? "t" : "uv"))}, c); return float4(c, 1); }}\n");
			D3DCompileResult compiled = D3DShaderCompiler.Compile(source.ToString(), "main", "ps_5_0", []);
			await Assert.That(compiled.Success).IsTrue().Because(compiled.Messages + "\n" + source);
		}
	}
}
