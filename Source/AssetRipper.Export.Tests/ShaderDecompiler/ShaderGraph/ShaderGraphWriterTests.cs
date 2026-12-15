using AssetRipper.ShaderDecompiler.Results;
using AssetRipper.ShaderDecompiler.ShaderGraph;
using AssetRipper.ShaderDecompiler.ShaderGraph.Expressions;
using AssetRipper.ShaderDecompiler.ShaderGraph.Graph;
using AssetRipper.ShaderDecompiler.ShaderGraph.Programs;
using AssetRipper.ShaderDecompiler.ShaderGraph.Properties;
using AssetRipper.ShaderDecompiler.ShaderGraph.Surface;
using AssetRipper.ShaderDecompiler.ShaderGraph.Target;
using AssetRipper.ShaderDecompiler.Validation;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader.SerializedShader;
using System.Text;
using System.Text.Json;

namespace AssetRipper.Export.Tests.ShaderDecompiler.ShaderGraph;

/// <summary>
/// Tests for the multi-JSON writer, the Custom Function fallback, the target settings and the asset helpers.
/// </summary>
internal class ShaderGraphWriterTests
{
	internal static List<JsonElement> Parse(string text)
	{
		List<JsonElement> objects = [];
		byte[] bytes = Encoding.UTF8.GetBytes(text);
		JsonReaderOptions options = new();
		options.AllowMultipleValues = true;
		Utf8JsonReader reader = new(bytes, options);
		while (reader.Read())
		{
			if (reader.TokenType == JsonTokenType.StartObject)
			{
				using JsonDocument document = JsonDocument.ParseValue(ref reader);
				objects.Add(document.RootElement.Clone());
			}
		}
		return objects;
	}

	private static IEnumerable<string> References(JsonElement element)
	{
		switch (element.ValueKind)
		{
			case JsonValueKind.Object:
				if (element.EnumerateObject().Count() == 1 && element.TryGetProperty("m_Id", out JsonElement id) && id.ValueKind == JsonValueKind.String)
				{
					yield return id.GetString()!;
				}
				foreach (JsonProperty property in element.EnumerateObject())
				{
					foreach (string reference in References(property.Value))
					{
						yield return reference;
					}
				}
				break;
			case JsonValueKind.Array:
				foreach (JsonElement item in element.EnumerateArray())
				{
					foreach (string reference in References(item))
					{
						yield return reference;
					}
				}
				break;
		}
	}

	private static GraphDocument CreateDocument(SgExpressionFactory factory, Dictionary<SurfaceBlockKind, SurfaceBlock> blocks, out List<ShaderGraphBlockReport> reports, out GraphAssembler assembler)
	{
		GraphTargetSettings settings = new();
		settings.Kind = GraphTargetKind.UniversalUnlit;
		GraphDocument document = new("Tests/Writer", "Tests", settings);
		document.Properties.Add(new GraphProperty("_BaseMap", "Base Map", GraphPropertyType.Texture2D));
		GraphProperty color = new("_BaseColor", "Base Color", GraphPropertyType.Color);
		color.Value = [1, 0.5f, 0.25f, 1];
		document.Properties.Add(color);
		assembler = new GraphAssembler(document, factory);
		reports = assembler.Assemble(blocks, []);
		return document;
	}

	private static Dictionary<SurfaceBlockKind, SurfaceBlock> ColorBlock(SgExpression[] lanes)
	{
		SurfaceBlock baseColor = new(SurfaceBlockKind.BaseColor);
		baseColor.SetRecovered(lanes, "test");
		Dictionary<SurfaceBlockKind, SurfaceBlock> blocks = [];
		blocks.Add(SurfaceBlockKind.BaseColor, baseColor);
		return blocks;
	}

	[Test]
	public async Task EveryReferenceInTheWrittenGraphResolvesAndTheOutputIsStable()
	{
		SgExpressionFactory factory = new();
		SgExpression[] lanes = [.. Enumerable.Range(0, 3).Select(c => factory.Source(new SgSource(SgSourceKind.Property, "_BaseColor", c)))];
		GraphDocument document = CreateDocument(factory, ColorBlock(lanes), out _, out _);

		string text = ShaderGraphJsonWriter.Write(document);
		List<JsonElement> objects = Parse(text);
		HashSet<string> ids = new(objects.Select(o => o.GetProperty("m_ObjectId").GetString()!), StringComparer.Ordinal);
		string[] unresolved = [.. objects.SelectMany(References).Where(r => r.Length > 0 && !ids.Contains(r))];
		JsonElement property = objects.First(o => o.GetProperty("m_Type").GetString()!.EndsWith("ColorShaderProperty", StringComparison.Ordinal));

		using (Assert.Multiple())
		{
			await Assert.That(objects[0].GetProperty("m_Type").GetString()).IsEqualTo("UnityEditor.ShaderGraph.GraphData");
			await Assert.That(unresolved).IsEmpty();
			await Assert.That(property.GetProperty("m_OverrideReferenceName").GetString()).IsEqualTo("_BaseColor");
			await Assert.That(property.GetProperty("m_Name").GetString()).IsEqualTo("Base Color");
			await Assert.That(objects[0].GetProperty("m_Edges").GetArrayLength()).IsEqualTo(1);
			await Assert.That(ShaderGraphJsonWriter.Write(document)).IsEqualTo(text);
		}
	}

	[Test]
	public async Task ValuesWithoutNodesBecomeACustomFunctionThatCompiles()
	{
		SgExpressionFactory factory = new();
		SgTexture texture = new("_BaseMap", "sampler_BaseMap", SgSampleKind.Gradient, 2, 2);
		SgExpression u = factory.Source(new SgSource(SgSourceKind.Semantic, SgSource.Uv0, 0));
		SgExpression v = factory.Source(new SgSource(SgSourceKind.Semantic, SgSource.Uv0, 1));
		SgExpression[] arguments = [u, v, factory.Constant(0.01f), factory.Constant(0), factory.Constant(0), factory.Constant(0.01f)];
		SgExpression[] lanes = [.. Enumerable.Range(0, 3).Select(c => factory.Multiply(factory.Sample(texture, c, arguments), factory.Source(new SgSource(SgSourceKind.Property, "_BaseColor", c))))];
		GraphDocument document = CreateDocument(factory, ColorBlock(lanes), out List<ShaderGraphBlockReport> reports, out GraphAssembler assembler);
		GraphNode function = document.Nodes.Single(n => n.TypeName.EndsWith("CustomFunctionNode", StringComparison.Ordinal));

		using (Assert.Multiple())
		{
			await Assert.That(reports.Single(r => r.Block == SurfaceBlockKind.BaseColor).Method).IsEqualTo(BlockReconstruction.NodesAndCustomFunction);
			await Assert.That(assembler.SurfaceCode).Contains("SAMPLE_TEXTURE2D_GRAD(BaseMap.tex, BaseMap.samplerstate");
			await Assert.That(assembler.SurfaceCode).Contains("not the original graph");
			await Assert.That(document.Edges.Count(e => e.To == function)).IsEqualTo(function.Slots.Count(s => !s.IsOutput));
		}

		Skip.Unless(D3DShaderCompiler.IsAvailable, ShaderRoundTrip.Requirement);
		StringBuilder source = new();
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

	[Test]
	public async Task ValuesThatAreNotFiniteAreWrittenAsZeroWithANote()
	{
		SgExpressionFactory factory = new();
		GraphDocument document = CreateDocument(factory, ColorBlock([factory.Constant(float.NaN), factory.Constant(0.5f), factory.Constant(1)]), out _, out _);
		GraphProperty broken = new("_Broken", "Broken", GraphPropertyType.Integer);
		broken.Value = [float.NaN];
		broken.RangeMax = float.PositiveInfinity;
		document.Properties.Add(broken);

		List<string> notes = [];
		string text = ShaderGraphJsonWriter.Write(document, notes);
		List<JsonElement> objects = Parse(text);
		JsonElement property = objects.Single(o => o.TryGetProperty("m_OverrideReferenceName", out JsonElement name) && name.GetString() == "_Broken");
		JsonElement slot = objects.Single(o => o.GetProperty("m_Type").GetString() == "UnityEditor.ShaderGraph.ColorRGBMaterialSlot");

		using (Assert.Multiple())
		{
			await Assert.That(property.GetProperty("m_Value").GetSingle()).IsEqualTo(0f);
			await Assert.That(property.GetProperty("m_RangeValues").GetProperty("y").GetSingle()).IsEqualTo(0f);
			await Assert.That(slot.GetProperty("m_Value").GetProperty("x").GetSingle()).IsEqualTo(0f);
			await Assert.That(slot.GetProperty("m_Value").GetProperty("y").GetSingle()).IsEqualTo(0.5f);
			await Assert.That(notes).Contains("The m_Value of property _Broken was NaN, which a graph cannot hold; 0 was written.");
			await Assert.That(notes.Count).IsEqualTo(4).Because("the property value and range and the slot value and its default color each held a value that is not finite");
		}
	}

	[Test]
	public async Task GraphWithAValueWrittenAsZeroIsPartial()
	{
		SgExpressionFactory factory = new();
		ShaderGraphReconstructionResult infinite = BuildGraph(factory, factory.Constant(float.PositiveInfinity));
		ShaderGraphReconstructionResult finite = BuildGraph(factory, factory.Constant(0.25f));

		using (Assert.Multiple())
		{
			await Assert.That(infinite.HasGraph).IsTrue();
			await Assert.That(infinite.Status).IsEqualTo(ShaderGraphReconstructionStatus.Partial)
				.Because("the 0 written in place of infinity changes what the block computes");
			await Assert.That(infinite.Notes.Any(n => n.Contains("which a graph cannot hold; 0 was written", StringComparison.Ordinal))).IsTrue();
			await Assert.That(UniversalShaderGraphReconstructor.Convert(infinite).Status).IsEqualTo(DecompilationStatus.Partial);
			await Assert.That(finite.Status).IsEqualTo(ShaderGraphReconstructionStatus.Nodes);
		}

		static ShaderGraphReconstructionResult BuildGraph(SgExpressionFactory factory, SgExpression red)
		{
			GraphTargetSettings settings = new();
			settings.Kind = GraphTargetKind.UniversalUnlit;
			GraphDocument document = new("Tests/NotFinite", "Tests", settings);
			ShaderGraphReconstructionResult result = new("Tests/NotFinite");
			ShaderGraphReconstruction.Build(document, factory, ColorBlock([red, factory.Constant(0.5f), factory.Constant(1)]), new GraphPassSet(), result);
			return result;
		}
	}

	[Test]
	public async Task ValuesThatShareSubexpressionsAreAssembledWithoutWalkingEveryPath()
	{
		SgExpressionFactory factory = new();
		// The texel size has no node, so the value takes the Custom Function path. Every level uses the one below twice, so a
		// walk that does not remember the nodes it has seen takes 2^60 steps.
		SgExpression value = factory.Source(new SgSource(SgSourceKind.Global, "_BaseMap_TexelSize", 0));
		for (int i = 0; i < 60; i++)
		{
			value = factory.MinMax(true, value, factory.Multiply(value, factory.Constant(0.5f)));
		}

		CreateDocument(factory, ColorBlock([value, value, value]), out List<ShaderGraphBlockReport> reports, out GraphAssembler assembler);

		using (Assert.Multiple())
		{
			await Assert.That(reports.Single().Method).IsEqualTo(BlockReconstruction.NodesAndCustomFunction);
			await Assert.That(assembler.SurfaceCode).Contains("_BaseMap_TexelSize");
		}
	}

	[Test]
	public async Task ValueTooDeepForTheStackThrowsACatchableException()
	{
		SgExpressionFactory factory = new();
		SgExpression value = factory.Source(new SgSource(SgSourceKind.Property, "_BaseColor", 0));
		for (int i = 0; i < 200_000; i++)
		{
			value = factory.MinMax(i % 2 == 0, value, factory.Constant(i));
		}

		// The reconstruction turns this exception into a failed graph; a stack overflow would end the whole export.
		await Assert.That(() => CreateDocument(factory, ColorBlock([value, value, value]), out _, out _)).Throws<InsufficientExecutionStackException>();
	}

	[Test]
	public async Task ConstantBlocksAreWrittenIntoTheBlockSlot()
	{
		SgExpressionFactory factory = new();
		GraphDocument document = CreateDocument(factory, ColorBlock([factory.Constant(0.25f), factory.Constant(0.5f), factory.Constant(1)]), out List<ShaderGraphBlockReport> reports, out _);

		using (Assert.Multiple())
		{
			await Assert.That(reports.Single().Method).IsEqualTo(BlockReconstruction.Constant);
			await Assert.That(document.FragmentBlocks.Single().Slots[0].Value[1]).IsEqualTo(0.5f);
			await Assert.That(document.Edges).IsEmpty();
		}
	}

	[Test]
	[Arguments(BlendMode.One, BlendMode.Zero, CullMode.Back, ZWrite.On, 0, 2, 0)]
	[Arguments(BlendMode.SrcAlpha, BlendMode.OneMinusSrcAlpha, CullMode.Off, ZWrite.Off, 1, 0, 0)]
	[Arguments(BlendMode.SrcAlpha, BlendMode.OneMinusSrcAlpha, CullMode.Front, ZWrite.On, 1, 1, 1)]
	[Arguments(BlendMode.One, BlendMode.Zero, CullMode.Back, ZWrite.Off, 0, 2, 2)]
	public async Task FixedRenderStateGivesSurfaceTypeRenderFaceAndDepthWrite(BlendMode source, BlendMode destination, CullMode cull, ZWrite zWrite, int surface, int face, int zWriteControl)
	{
		GraphTargetSettings settings = new();
		settings.Kind = GraphTargetKind.UniversalUnlit;
		GraphTargetReader.ApplyRenderState(settings, source, destination, cull, ZTest.LEqual, zWrite);

		using (Assert.Multiple())
		{
			await Assert.That(settings.SurfaceType).IsEqualTo(surface);
			await Assert.That(settings.RenderFace).IsEqualTo(face);
			await Assert.That(settings.ZWriteControl).IsEqualTo(zWriteControl);
			await Assert.That(settings.ZTestMode).IsEqualTo(4);
		}
	}

	[Test]
	public async Task AdditiveAndMultiplyBlendingAreRecognized()
	{
		GraphTargetSettings additive = new();
		GraphTargetReader.ApplyRenderState(additive, BlendMode.SrcAlpha, BlendMode.One, CullMode.Back, ZTest.LEqual, ZWrite.Off);
		GraphTargetSettings multiply = new();
		GraphTargetReader.ApplyRenderState(multiply, BlendMode.DstColor, BlendMode.Zero, CullMode.Back, ZTest.LEqual, ZWrite.Off);

		using (Assert.Multiple())
		{
			await Assert.That(additive.AlphaMode).IsEqualTo(2);
			await Assert.That(multiply.AlphaMode).IsEqualTo(3);
		}
	}

	[Test]
	public async Task MetaNamesTheShaderGraphImporterAndMaterialsUseTheMainObjectId()
	{
		string meta = ShaderGraphReconstruction.CreateMeta("0123456789abcdef0123456789abcdef");
		long mainObjectFileId = ShaderGraphReconstruction.MainObjectFileId;

		using (Assert.Multiple())
		{
			await Assert.That(meta).Contains("guid: 0123456789abcdef0123456789abcdef");
			await Assert.That(meta).Contains($"script: {{fileID: 11500000, guid: {ShaderGraphReconstruction.ImporterScriptGuid}, type: 3}}");
			await Assert.That(meta).DoesNotContain("\r");
			await Assert.That(mainObjectFileId).IsEqualTo(-6465566751694194690);
			await Assert.That(ShaderGraphReconstruction.SplitName("Shader Graphs/Water/Lake")).IsEqualTo(("Shader Graphs/Water", "Lake"));
		}
	}
}
