using AssetRipper.Export.Tests.ShaderDecompiler.Vulkan;
using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.ShaderDecompiler.ShaderGraph.Expressions;
using AssetRipper.ShaderDecompiler.ShaderGraph.Programs;
using AssetRipper.ShaderDecompiler.Usil;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader;

namespace AssetRipper.Export.Tests.ShaderDecompiler.ShaderGraph;

/// <summary>
/// Tests for reading Vulkan programs into the Shader Graph reconstruction.
/// </summary>
internal class VulkanGraphProgramsTests
{
	private static readonly (uint, VertexComponent)[] PositionAndTexcoord = [(0, VertexComponent.Attrib1), (4, VertexComponent.Attrib2)];

	[Test]
	public async Task UnlitVulkanProgramEvaluatesLikeTheDirect3DOne()
	{
		(byte[] vertexCode, byte[] fragmentCode) = VulkanTestPrograms.UnlitTextured();
		ShaderSubProgramData data = VulkanTestPrograms.SubProgram(VulkanTestPrograms.ProgramData(vertexCode, fragmentCode), PositionAndTexcoord);
		ShaderParameters parameters = VulkanTestPrograms.UnlitParameters();
		SgExpressionFactory factory = new();
		HashSet<string> properties = new(["_Color"], StringComparer.Ordinal);

		(UShaderProgram vertexProgram, ShaderParameters vertexParameters) = VulkanGraphPrograms.Convert(data, parameters, VulkanTestPrograms.Unity6, ShaderType.Vertex);
		ProgramEvaluation vertex = ProgramInterpreter.Evaluate(vertexProgram, vertexParameters, factory, (register, lane) => Attribute(vertexProgram, register, lane, factory), properties);
		(UShaderProgram fragmentProgram, ShaderParameters fragmentParameters) = VulkanGraphPrograms.Convert(data, parameters, VulkanTestPrograms.Unity6, ShaderType.Fragment);
		ProgramEvaluation fragment = ProgramInterpreter.Evaluate(fragmentProgram, fragmentParameters, factory, (register, lane) => Interpolator(fragmentProgram, vertex, register, lane, factory), properties);

		SgExpression clipY = vertex.GetOutput("SV_Position", 0)![1]!;
		SgExpression red = fragment.GetOutput("SV_Target", 0)![0]!;
		HashSet<SgSource> redLeaves = SgExpressionQueries.Sources(red);
		using (Assert.Multiple())
		{
			// The clip position is unity_MatrixVP times the world position, with Unity's Y flip removed.
			await Assert.That(clipY.Op).IsEqualTo(SgOp.Add);
			await Assert.That(SgExpressionQueries.Reads(clipY, SgSourceKind.Global, "unity_MatrixVP")).IsTrue();
			await Assert.That(red.Op).IsEqualTo(SgOp.Multiply);
			await Assert.That(red.Children.Any(c => c.Op == SgOp.Sample && c.Texture!.Name == "_MainTex")).IsTrue();
			await Assert.That(redLeaves).Contains(new SgSource(SgSourceKind.Property, "_Color", 0));
			await Assert.That(redLeaves).Contains(new SgSource(SgSourceKind.Interpolator, "TEXCOORD0", 0)).Because("the varying is matched to the vertex output of the same location");
		}
	}

	[Test]
	public async Task UnorderedAccessViewsGetTheRegistersTheDecompilerGivesThem()
	{
		// Unity recorded u1 for the view, which the second render target takes, so it moves to u2.
		ShaderParameters parameters = new();
		parameters.Uavs.Add(new UavParameter("_Log", VulkanTestPrograms.FragmentBinding(0, 1), 1));
		byte[] programData = VulkanTestPrograms.ProgramData(VulkanTestPrograms.PassThroughVertex(), VulkanTestPrograms.TwoTargetsAndAStorageImageFragment());
		ShaderSubProgramData data = VulkanTestPrograms.SubProgram(programData, PositionAndTexcoord);

		(_, ShaderParameters graphParameters) = VulkanGraphPrograms.Convert(data, parameters, VulkanTestPrograms.Unity6, ShaderType.Fragment);
		VulkanTestPrograms.Result decompiled = VulkanTestPrograms.Decompile(data, parameters);

		using (Assert.Multiple())
		{
			await Assert.That(graphParameters.Uavs.Single().Index).IsEqualTo(2);
			await Assert.That(graphParameters.Uavs.Single().Index).IsEqualTo(decompiled.Fragment.Parameters.Uavs.Single().Index);
		}
	}

	private static SgExpression Attribute(UShaderProgram program, int register, int lane, SgExpressionFactory factory)
	{
		UsilInputOutput input = program.Inputs.First(i => i.Register == register && (i.Mask & (1 << lane)) != 0);
		string name = InterpolatorClassifier.GetAttributeName(input.SemanticName, input.SemanticIndex);
		return factory.Source(new SgSource(SgSourceKind.Attribute, name, lane - input.FirstComponent));
	}

	private static SgExpression Interpolator(UShaderProgram program, ProgramEvaluation vertex, int register, int lane, SgExpressionFactory factory)
	{
		UsilInputOutput input = program.Inputs.First(i => i.Register == register && (i.Mask & (1 << lane)) != 0);
		int component = lane - input.FirstComponent;
		SgExpression? value = vertex.GetOutput(input.SemanticName, input.SemanticIndex)?[component];
		return InterpolatorClassifier.Classify(value, component, $"{input.SemanticName}{input.SemanticIndex}", factory);
	}
}
