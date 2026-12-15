using AssetRipper.ShaderDecompiler.Programs;
using AssetRipper.ShaderDecompiler.Reconstruction;
using AssetRipper.ShaderDecompiler.Results;
using AssetRipper.ShaderDecompiler.ShaderGraph;
using AssetRipper.ShaderDecompiler.ShaderGraph.Expressions;
using AssetRipper.ShaderDecompiler.ShaderGraph.Programs;
using AssetRipper.ShaderDecompiler.ShaderGraph.Surface;
using TUnit.Assertions.Enums;

namespace AssetRipper.Export.Tests.ShaderDecompiler.ShaderGraph;

/// <summary>
/// Tests for the reconstructor the shader export uses.
/// </summary>
internal class UniversalShaderGraphReconstructorTests
{
	[Test]
	public async Task TheExportUsesTheUniversalReconstructorByDefault()
	{
		await Assert.That(ShaderGraphReconstructorRegistry.Reconstructor).IsTypeOf<UniversalShaderGraphReconstructor>();
	}

	[Test]
	public async Task ShaderThatIsNotAGraphIsSkippedWithoutText()
	{
		ShaderGraphReconstructionResult result = UniversalShaderGraphReconstructor.Convert(new ShaderGraphReconstructionReport("Custom/Plain"));

		using (Assert.Multiple())
		{
			await Assert.That(result.Status).IsEqualTo(DecompilationStatus.Skipped);
			await Assert.That(result.GraphText).IsEmpty();
			await Assert.That(result.Reasons).IsEmpty();
		}
	}

	[Test]
	public async Task GraphOfNodesIsOkAndSaysItIsNotTheOriginal()
	{
		ShaderGraphReconstructionReport graph = new("Shader Graphs/Unlit");
		graph.Status = ShaderGraphReconstructionStatus.Nodes;
		graph.Text = "{}";
		graph.Blocks.Add(new ShaderGraphBlockReport(SurfaceBlockKind.BaseColor, BlockReconstruction.Nodes, string.Empty));

		ShaderGraphReconstructionResult result = UniversalShaderGraphReconstructor.Convert(graph);

		using (Assert.Multiple())
		{
			await Assert.That(result.Status).IsEqualTo(DecompilationStatus.Ok);
			await Assert.That(result.GraphText).IsEqualTo("{}");
			await Assert.That(result.Reasons.Single()).IsEqualTo("Rebuilt from the compiled shader; this is not the original graph.");
		}
	}

	[Test]
	public async Task BlockThatWasNotRecoveredMakesTheGraphPartial()
	{
		ShaderGraphReconstructionReport graph = new("Shader Graphs/Lit");
		graph.Status = ShaderGraphReconstructionStatus.Partial;
		graph.Text = "{}";
		graph.Blocks.Add(new ShaderGraphBlockReport(SurfaceBlockKind.BaseColor, BlockReconstruction.Nodes, string.Empty));
		graph.Blocks.Add(new ShaderGraphBlockReport(SurfaceBlockKind.Occlusion, BlockReconstruction.NotRecovered, string.Empty));

		ShaderGraphReconstructionResult result = UniversalShaderGraphReconstructor.Convert(graph);

		using (Assert.Multiple())
		{
			await Assert.That(result.Status).IsEqualTo(DecompilationStatus.Partial);
			await Assert.That(result.Reasons).Contains("Occlusion: NotRecovered");
			await Assert.That(result.Reasons).DoesNotContain("BaseColor: Nodes");
		}
	}

	[Test]
	public async Task ReasonsPutMissingBlocksFirstAndTheReminderThatTheGraphIsRebuiltLast()
	{
		ShaderGraphReconstructionReport graph = new("Shader Graphs/Lit");
		graph.Status = ShaderGraphReconstructionStatus.Partial;
		graph.Text = "{}";
		ShaderGraphBlockReport assumed = new(SurfaceBlockKind.VertexNormal, BlockReconstruction.Default, string.Empty);
		assumed.Notes.Add("No vertex program outputs a transformed copy of the vertex direction; the mesh value is assumed.");
		ShaderGraphBlockReport read = new(SurfaceBlockKind.VertexPosition, BlockReconstruction.Default, "DepthOnly vertex program");
		read.Notes.Add("The vertex program transforms the mesh position unchanged.");
		graph.Blocks.Add(read);
		graph.Blocks.Add(assumed);
		graph.Blocks.Add(new ShaderGraphBlockReport(SurfaceBlockKind.Emission, BlockReconstruction.CustomFunction, string.Empty));
		graph.Blocks.Add(new ShaderGraphBlockReport(SurfaceBlockKind.Occlusion, BlockReconstruction.NotRecovered, string.Empty));
		graph.Notes.Add("Pass Universal Forward: no Direct3D 11 variant.");
		graph.SettingNotes.Add("_Mask was a texture set inside a node; it becomes a hidden property without a texture, so assign the texture again.");

		ShaderGraphReconstructionResult result = UniversalShaderGraphReconstructor.Convert(graph);

		await Assert.That(result.Reasons).IsEquivalentTo(
		[
			"Occlusion: NotRecovered",
			"Emission: CustomFunction",
			"VertexNormal: No vertex program outputs a transformed copy of the vertex direction; the mesh value is assumed.",
			"Pass Universal Forward: no Direct3D 11 variant.",
			"_Mask was a texture set inside a node; it becomes a hidden property without a texture, so assign the texture again.",
			UniversalShaderGraphReconstructor.NotTheOriginalGraph,
		], CollectionOrdering.Matching);
	}

	[Test]
	[Arguments(true, false)]
	[Arguments(false, true)]
	public async Task PassThatCouldNotBeFollowedCompletelyMakesTheGraphPartial(bool unsupportedInstructions, bool conditionalReturn)
	{
		SgExpressionFactory factory = new();
		SgExpression[] color = [factory.Constant(1), factory.Constant(1), factory.Constant(1), factory.Constant(1)];
		ProgramEvaluation incomplete = GraphTestPrograms.Synthetic(color);
		incomplete.HasUnsupportedInstructions = unsupportedInstructions;
		incomplete.HasConditionalReturn = conditionalReturn;
		GraphPassSet passes = new();
		passes.Forward = new GraphPassProgram(null!, "Universal Forward", "UniversalForward", ShaderKeywordSet.Empty, null, incomplete);
		GraphPassSet complete = new();
		complete.Forward = new GraphPassProgram(null!, "Universal Forward", "UniversalForward", ShaderKeywordSet.Empty, null, GraphTestPrograms.Synthetic(color));
		List<ShaderGraphBlockReport> blocks = [new ShaderGraphBlockReport(SurfaceBlockKind.BaseColor, BlockReconstruction.Constant, "Universal Forward pass output")];

		using (Assert.Multiple())
		{
			await Assert.That(ShaderGraphReconstruction.GetStatus(blocks, passes, false)).IsEqualTo(ShaderGraphReconstructionStatus.Partial)
				.Because("values read from a pass that could not be followed can be wrong without looking unknown");
			await Assert.That(ShaderGraphReconstruction.GetStatus(blocks, complete, false)).IsEqualTo(ShaderGraphReconstructionStatus.Nodes);
		}
	}

	[Test]
	public async Task UnsupportedTargetFailsWithItsReason()
	{
		ShaderGraphReconstructionReport graph = new("Shader Graphs/Fullscreen");
		graph.Status = ShaderGraphReconstructionStatus.Unsupported;
		graph.Notes.Add("The target is not supported yet.");

		ShaderGraphReconstructionResult result = UniversalShaderGraphReconstructor.Convert(graph);

		using (Assert.Multiple())
		{
			await Assert.That(result.Status).IsEqualTo(DecompilationStatus.Failed);
			await Assert.That(result.GraphText).IsEmpty();
			await Assert.That(result.Reasons.Single()).IsEqualTo("The target is not supported yet.");
		}
	}
}
