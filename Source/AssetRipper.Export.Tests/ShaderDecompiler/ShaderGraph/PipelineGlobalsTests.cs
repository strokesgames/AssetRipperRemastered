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

namespace AssetRipper.Export.Tests.ShaderDecompiler.ShaderGraph;

/// <summary>
/// Tests for the pipeline values (main light, camera, transforms) that a graph reads through Custom Function code.
/// </summary>
internal class PipelineGlobalsTests
{
	private static SgExpression Global(SgExpressionFactory factory, string name, int component)
	{
		return factory.Source(new SgSource(SgSourceKind.Global, name, component));
	}

	private static SgExpression Property(SgExpressionFactory factory, string name, int component)
	{
		return factory.Source(new SgSource(SgSourceKind.Property, name, component));
	}

	/// <summary>
	/// A cel-shaded color as Unlit graphs that light themselves compute it: the shadow color where the normal faces away from
	/// the main light, the light color elsewhere, times the base color.
	/// </summary>
	private static SgExpression[] CelShadedColor(SgExpressionFactory factory)
	{
		SgExpression facing = factory.Add(Enumerable.Range(0, 3).Select(c => factory.Multiply(
			factory.Source(new SgSource(SgSourceKind.Semantic, SgSource.NormalWorld, c)),
			Global(factory, "_MainLightPosition", c))));
		SgExpression lit = factory.Unary(SgOp.Ceiling, factory.Unary(SgOp.Saturate, factory.Multiply(facing, Global(factory, "unity_LightData", 2))));
		SgExpression shadowed = factory.Compare(SgCompare.Less, lit, factory.Constant(1), false);
		return [.. Enumerable.Range(0, 3).Select(c => factory.Multiply(
			factory.Select(shadowed, Property(factory, "_ShadowColor", c), Global(factory, "_MainLightColor", c)),
			Property(factory, "_BaseColor", c)))];
	}

	private static GraphDocument CreateDocument(GraphTargetKind kind)
	{
		GraphTargetSettings settings = new();
		settings.Kind = kind;
		GraphDocument document = new("Tests/Pipeline", "Tests", settings);
		document.Properties.Add(new GraphProperty("_BaseColor", "Base Color", GraphPropertyType.Color));
		document.Properties.Add(new GraphProperty("_ShadowColor", "Shadow Color", GraphPropertyType.Color));
		return document;
	}

	private static GraphPassProgram Pass(string name, ProgramEvaluation fragment)
	{
		return new GraphPassProgram(null!, name, name, ShaderKeywordSet.Empty, null, fragment);
	}

	[Test]
	public async Task UnlitColorLitByTheMainLightIsRecoveredAsCodeThatReadsThePipeline()
	{
		SgExpressionFactory factory = new();
		GraphPassSet passes = new();
		passes.Forward = Pass("Universal Forward", GraphTestPrograms.Synthetic([.. CelShadedColor(factory), factory.Constant(1)]));
		GraphTargetSettings settings = new();
		settings.Kind = GraphTargetKind.UniversalUnlit;

		Dictionary<SurfaceBlockKind, SurfaceBlock> blocks = new SurfaceExtractor(factory, new HashSet<string>(StringComparer.Ordinal), settings).Extract(GraphTargetKind.UniversalUnlit, passes);
		GraphDocument document = CreateDocument(GraphTargetKind.UniversalUnlit);
		GraphAssembler assembler = new(document, factory);
		List<ShaderGraphBlockReport> reports = assembler.Assemble(blocks, []);
		ShaderGraphBlockReport baseColor = reports.Single(r => r.Block == SurfaceBlockKind.BaseColor);

		using (Assert.Multiple())
		{
			await Assert.That(blocks[SurfaceBlockKind.BaseColor].Status).IsEqualTo(SurfaceBlockStatus.Recovered);
			await Assert.That(baseColor.Method).IsEqualTo(BlockReconstruction.NodesAndCustomFunction).Or.IsEqualTo(BlockReconstruction.CustomFunction);
			await Assert.That(assembler.SurfaceCode).Contains("_MainLightColor.");
			await Assert.That(assembler.SurfaceCode).Contains("unity_LightData.z");
			await Assert.That(assembler.SurfaceCode).Contains("#if SHADERGRAPH_PREVIEW");
			await Assert.That(baseColor.Notes.Any(n => n.Contains("_MainLightColor, _MainLightPosition, unity_LightData", StringComparison.Ordinal))).IsTrue();
		}
	}

	[Test]
	public async Task LitTargetsDoNotTakeTheMainLightForASurfaceInput()
	{
		SgExpressionFactory factory = new();
		GraphPassSet passes = new();
		passes.Forward = Pass("Universal Forward", GraphTestPrograms.Synthetic([.. CelShadedColor(factory), factory.Constant(1)]));
		GraphTargetSettings settings = new();
		settings.Kind = GraphTargetKind.UniversalLit;

		Dictionary<SurfaceBlockKind, SurfaceBlock> blocks = new SurfaceExtractor(factory, new HashSet<string>(StringComparer.Ordinal), settings).Extract(GraphTargetKind.UniversalLit, passes);

		// The Lit target lights the surface itself, so its emission is the terms that read no light.
		await Assert.That(blocks[SurfaceBlockKind.Emission].Status).IsNotEqualTo(SurfaceBlockStatus.Recovered);
	}

	[Test]
	public async Task NotRecoveredBlockNamesTheInputsItCouldNotRead()
	{
		SgExpressionFactory factory = new();
		SgExpression fog = factory.Source(new SgSource(SgSourceKind.Interpolator, "INTERP3", 0));
		SgExpression[] color = [.. Enumerable.Range(0, 3).Select(c => factory.Multiply(fog, Global(factory, "unity_FogColor", c))), factory.Constant(1)];
		GraphPassSet passes = new();
		passes.Forward = Pass("Universal Forward", GraphTestPrograms.Synthetic(color));
		GraphTargetSettings settings = new();
		settings.Kind = GraphTargetKind.UniversalUnlit;

		SurfaceBlock baseColor = new SurfaceExtractor(factory, new HashSet<string>(StringComparer.Ordinal), settings).Extract(GraphTargetKind.UniversalUnlit, passes)[SurfaceBlockKind.BaseColor];

		using (Assert.Multiple())
		{
			await Assert.That(baseColor.Status).IsEqualTo(SurfaceBlockStatus.NotRecovered);
			await Assert.That(baseColor.Notes.Single()).EndsWith(": interpolator INTERP3, unity_FogColor.");
		}
	}

	[Test]
	public async Task MatricesAreReadThroughTheUnityMatrixMacros()
	{
		using (Assert.Multiple())
		{
			await Assert.That(PipelineGlobals.Emit("unity_WorldToObject", [1, 13])).IsEqualTo("(UNITY_MATRIX_I_M)._m01_m31");
			await Assert.That(PipelineGlobals.Emit("unity_ObjectToWorld", [3, 7, 11])).IsEqualTo("(UNITY_MATRIX_M)._m03_m13_m23");
			await Assert.That(PipelineGlobals.Emit("_ProjectionParams", [0])).IsEqualTo("_ProjectionParams.x");
			await Assert.That(PipelineGlobals.IsKnown("unity_FogColor")).IsFalse().Because("the Unlit target applies fog itself");
		}
	}

	[Test]
	public async Task PreviewStandInsCoverOnlyValuesThePreviewDoesNotDeclare()
	{
		List<string> lines = PipelineGlobals.GetPreviewStandIns(["_ProjectionParams", "_MainLightColor", "unity_ObjectToWorld", "_MainLightColor"]);

		using (Assert.Multiple())
		{
			await Assert.That(lines[0]).IsEqualTo("#if SHADERGRAPH_PREVIEW");
			await Assert.That(lines[^1]).IsEqualTo("#endif");
			await Assert.That(lines.Count(l => l.StartsWith("float4 ", StringComparison.Ordinal))).IsEqualTo(1);
			await Assert.That(lines).Contains("float4 _MainLightColor = float4(1.0, 1.0, 1.0, 1.0);");
			await Assert.That(PipelineGlobals.GetPreviewStandIns(["_ProjectionParams", "unity_MatrixVP"])).IsEmpty();
		}
	}

	[Test]
	public async Task CodeThatReadsThePipelineCompilesInThePreviewAndInThePass()
	{
		SgExpressionFactory factory = new();
		SgExpression[] color = CelShadedColor(factory);
		// A vertex block that moves the vertex along the world X axis of the object.
		SgExpression[] offset = [.. Enumerable.Range(0, 3).Select(c => factory.Add(
			factory.Source(new SgSource(SgSourceKind.Semantic, SgSource.PositionObject, c)),
			factory.Multiply(Global(factory, "unity_WorldToObject", c * 4), Property(factory, "_BaseColor", 3))))];
		Dictionary<SurfaceBlockKind, SurfaceBlock> blocks = [];
		SurfaceBlock baseColor = new(SurfaceBlockKind.BaseColor);
		baseColor.SetRecovered(color, "test");
		blocks.Add(SurfaceBlockKind.BaseColor, baseColor);
		SurfaceBlock position = new(SurfaceBlockKind.VertexPosition);
		position.SetRecovered(offset, "test");
		blocks.Add(SurfaceBlockKind.VertexPosition, position);
		GraphDocument document = CreateDocument(GraphTargetKind.UniversalUnlit);
		GraphAssembler assembler = new(document, factory);
		List<ShaderGraphBlockReport> reports = assembler.Assemble(blocks, []);

		using (Assert.Multiple())
		{
			await Assert.That(reports.Single(r => r.Block == SurfaceBlockKind.VertexPosition).Method).IsNotEqualTo(BlockReconstruction.NotRecovered);
			await Assert.That(assembler.VertexCode).Contains("(UNITY_MATRIX_I_M)._m");
			await Assert.That(assembler.VertexCode).DoesNotContain("#if SHADERGRAPH_PREVIEW").Because("the preview declares the transform matrices");
		}

		Skip.Unless(D3DShaderCompiler.IsAvailable, ShaderRoundTrip.Requirement);
		foreach (bool preview in (bool[])[true, false])
		{
			foreach ((string code, string name, bool vertex) in ((string, string, bool)[])[(assembler.SurfaceCode, "RecoveredSurface", false), (assembler.VertexCode, "RecoveredVertex", true)])
			{
				GraphNode function = document.Nodes.Single(n => n.TypeName.EndsWith("CustomFunctionNode", StringComparison.Ordinal)
					&& n.Fields.Any(f => f.Key == "m_FunctionName" && Equals(f.Value, name)));
				string source = CompileUnit(function, code, name, preview, vertex);
				D3DCompileResult compiled = D3DShaderCompiler.Compile(source, "main", vertex ? "vs_5_0" : "ps_5_0", []);
				await Assert.That(compiled.Success).IsTrue().Because(compiled.Messages + "\n" + source);
			}
		}
	}

	/// <summary>
	/// A program that calls the Custom Function body the way Shader Graph does: in the preview without the pipeline's
	/// declarations and <c>SHADERGRAPH_PREVIEW</c> defined, in a pass with them.
	/// </summary>
	private static string CompileUnit(GraphNode function, string body, string name, bool preview, bool vertex)
	{
		StringBuilder source = new();
		if (preview)
		{
			source.Append("#define SHADERGRAPH_PREVIEW 1\n");
		}
		else
		{
			source.Append("float4 _MainLightPosition; float4 _MainLightColor; float4 _ScaledScreenParams; float4 _RTHandleScale;\n");
			source.Append("cbuffer UnityPerDraw { float4x4 unity_ObjectToWorld; float4x4 unity_WorldToObject; float4 unity_LODFade; float4 unity_WorldTransformParams; float4 unity_LightData; };\n");
		}
		if (preview)
		{
			source.Append("float4x4 unity_ObjectToWorld; float4x4 unity_WorldToObject;\n");
		}
		source.Append("#define UNITY_MATRIX_M unity_ObjectToWorld\n#define UNITY_MATRIX_I_M unity_WorldToObject\n");
		IEnumerable<string> parameters = function.Slots.Select(s => (s.IsOutput ? "out " : string.Empty) + s.Type switch
		{
			GraphSlotType.Vector1 => "float",
			GraphSlotType.Vector2 => "float2",
			GraphSlotType.Vector3 => "float3",
			_ => "float4",
		} + " " + s.ShaderOutputName);
		source.Append($"void {name}_float({string.Join(", ", parameters)})\n{{\n{body}\n}}\n");
		GraphSlot[] outputs = [.. function.Slots.Where(s => s.IsOutput)];
		source.Append($"float4 main(float4 v : TEXCOORD0) : {(vertex ? "SV_Position" : "SV_Target")}\n{{\n");
		foreach (GraphSlot output in outputs)
		{
			source.Append($"float4 {output.ShaderOutputName}_value = 0;\n");
		}
		string arguments = string.Join(", ", function.Slots.Select(s => s.IsOutput ? $"{s.ShaderOutputName}_value.{"xyzw"[..Width(s.Type)]}" : "v"));
		source.Append($"{name}_float({arguments});\nreturn {string.Join(" + ", outputs.Select(o => $"{o.ShaderOutputName}_value"))};\n}}\n");
		return source.ToString();
	}

	private static int Width(GraphSlotType type)
	{
		return type switch
		{
			GraphSlotType.Vector1 => 1,
			GraphSlotType.Vector2 => 2,
			GraphSlotType.Vector3 => 3,
			_ => 4,
		};
	}
}
