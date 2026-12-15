using AssetRipper.ShaderDecompiler.Reconstruction;
using AssetRipper.ShaderDecompiler.Results;
using AssetRipper.ShaderDecompiler.ShaderGraph;
using AssetRipper.ShaderDecompiler.ShaderGraph.Surface;
using GraphResult = AssetRipper.ShaderDecompiler.ShaderGraph.ShaderGraphReconstructionResult;
using HookResult = AssetRipper.ShaderDecompiler.Reconstruction.ShaderGraphReconstructionResult;

namespace AssetRipper.Tests.ShaderDecompiler.ShaderGraph;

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
		HookResult result = UniversalShaderGraphReconstructor.Convert(new GraphResult("Custom/Plain"));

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
		GraphResult graph = new("Shader Graphs/Unlit");
		graph.Status = ShaderGraphReconstructionStatus.Nodes;
		graph.Text = "{}";
		graph.Blocks.Add(new ShaderGraphBlockReport(SurfaceBlockKind.BaseColor, BlockReconstruction.Nodes, string.Empty));

		HookResult result = UniversalShaderGraphReconstructor.Convert(graph);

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
		GraphResult graph = new("Shader Graphs/Lit");
		graph.Status = ShaderGraphReconstructionStatus.Partial;
		graph.Text = "{}";
		graph.Blocks.Add(new ShaderGraphBlockReport(SurfaceBlockKind.BaseColor, BlockReconstruction.Nodes, string.Empty));
		graph.Blocks.Add(new ShaderGraphBlockReport(SurfaceBlockKind.Occlusion, BlockReconstruction.NotRecovered, string.Empty));

		HookResult result = UniversalShaderGraphReconstructor.Convert(graph);

		using (Assert.Multiple())
		{
			await Assert.That(result.Status).IsEqualTo(DecompilationStatus.Partial);
			await Assert.That(result.Reasons).Contains("Occlusion: NotRecovered");
			await Assert.That(result.Reasons).DoesNotContain("BaseColor: Nodes");
		}
	}

	[Test]
	public async Task UnsupportedTargetFailsWithItsReason()
	{
		GraphResult graph = new("Shader Graphs/Fullscreen");
		graph.Status = ShaderGraphReconstructionStatus.Unsupported;
		graph.Notes.Add("The target is not supported yet.");

		HookResult result = UniversalShaderGraphReconstructor.Convert(graph);

		using (Assert.Multiple())
		{
			await Assert.That(result.Status).IsEqualTo(DecompilationStatus.Failed);
			await Assert.That(result.GraphText).IsEmpty();
			await Assert.That(result.Reasons.Single()).IsEqualTo("The target is not supported yet.");
		}
	}
}
