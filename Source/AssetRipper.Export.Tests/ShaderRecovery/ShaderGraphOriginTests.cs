using AssetRipper.ShaderDecompiler.Reconstruction;
using AssetRipper.ShaderDecompiler.Results;
using AssetRipper.SourceGenerated.Classes.ClassID_48;
using AssetRipper.SourceGenerated.Subclasses.SerializedCustomEditorForRenderPipeline;
using AssetRipper.SourceGenerated.Subclasses.SerializedSubShader;
using UniversalShaderGraphReconstructor = AssetRipper.ShaderDecompiler.ShaderGraph.UniversalShaderGraphReconstructor;

namespace AssetRipper.Export.Tests.ShaderRecovery;

/// <summary>
/// Which shaders <see cref="ShaderGraphOrigin"/> takes as made with Shader Graph, the evidence it records, and how the
/// reconstructor handles evidence it cannot use.
/// </summary>
internal class ShaderGraphOriginTests
{
	[Test]
	public async Task ShaderGraphTagIsEvidence()
	{
		IShader shader = DecompiledShaderExporterTests.CreateShader();
		DecompiledShaderExporterTests.AddShaderGraphTags(shader);

		ShaderGraphOrigin? origin = ShaderGraphOrigin.Detect(shader);

		using (Assert.Multiple())
		{
			await Assert.That(origin).IsNotNull();
			await Assert.That(origin!.Evidence).IsEqualTo("ShaderGraphShader tag");
			await Assert.That(origin.TargetId).IsEqualTo("UniversalLitSubTarget");
		}
	}

	[Test]
	public async Task ShaderGraphMaterialEditorIsEvidence()
	{
		IShader shader = DecompiledShaderExporterTests.CreateShader();
		shader.ParsedForm!.CustomEditorName = "UnityEditor.ShaderGraph.PBRMasterGUI";

		await Assert.That(ShaderGraphOrigin.Detect(shader)?.Evidence).IsEqualTo("material editor UnityEditor.ShaderGraph.PBRMasterGUI");
	}

	[Test]
	public async Task ShaderGraphRenderPipelineEditorIsEvidence()
	{
		IShader shader = DecompiledShaderExporterTests.CreateShader();
		ISerializedCustomEditorForRenderPipeline editor = shader.ParsedForm!.CustomEditorForRenderPipelines!.AddNew();
		editor.CustomEditorName = "UnityEditor.ShaderGraphLitGUI";
		editor.RenderPipelineType = "UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset";

		await Assert.That(ShaderGraphOrigin.Detect(shader)?.Evidence).IsEqualTo("material editor UnityEditor.ShaderGraphLitGUI");
	}

	[Test]
	public async Task HandWrittenShaderHasNoEvidence()
	{
		IShader shader = DecompiledShaderExporterTests.CreateShader();
		shader.ParsedForm!.CustomEditorName = "UnityEditor.Rendering.Universal.ShaderGUI.LitShader";

		await Assert.That(ShaderGraphOrigin.Detect(shader)).IsNull();
	}

	[Test]
	public async Task GraphRecognizedOnlyByItsFallbackAndPassNamesIsEvidenceWithItsTarget()
	{
		IShader shader = DecompiledShaderExporterTests.CreateShader();
		shader.ParsedForm!.FallbackName = "Hidden/Shader Graph/FallbackError";
		ISerializedSubShader subShader = shader.ParsedForm.SubShaders.AddNew();
		subShader.Tags.Tags.Add("RenderPipeline", "UniversalPipeline");
		subShader.Tags.Tags.Add("UniversalMaterialType", "Unlit");
		subShader.Passes.AddNew().State.Name = "Universal Forward";

		ShaderGraphOrigin? origin = ShaderGraphOrigin.Detect(shader);

		using (Assert.Multiple())
		{
			await Assert.That(origin?.Evidence).IsEqualTo("the Hidden/Shader Graph/FallbackError fallback with Shader Graph pass names");
			await Assert.That(origin?.TargetId).IsEqualTo("UniversalUnlitSubTarget");
		}
	}

	[Test]
	public async Task ShaderGraphsNamePrefixIsEvidence()
	{
		IShader shader = DecompiledShaderExporterTests.CreateShader();
		shader.ParsedForm!.Name = "Shader Graphs/Water";

		await Assert.That(ShaderGraphOrigin.Detect(shader)?.Evidence).IsEqualTo("the Shader Graphs/ name prefix");
	}

	[Test]
	public async Task GraphWithEvidenceThatIsNotUniversalFailsWithAReasonInsteadOfBeingSkipped()
	{
		IShader shader = DecompiledShaderExporterTests.CreateShader();
		shader.ParsedForm!.CustomEditorName = "Rendering.HighDefinition.LitShaderGraphGUI";
		ShaderGraphOrigin? origin = ShaderGraphOrigin.Detect(shader);

		ShaderGraphReconstructionResult result = new UniversalShaderGraphReconstructor().Reconstruct(shader, DecompiledShaderExporterTests.Result(DecompilationStatus.Ok, "text"), origin);

		using (Assert.Multiple())
		{
			await Assert.That(origin?.Evidence).IsEqualTo("material editor Rendering.HighDefinition.LitShaderGraphGUI");
			await Assert.That(result.Status).IsEqualTo(DecompilationStatus.Failed);
			await Assert.That(result.Reasons).Contains("The target of this graph is not supported yet; only Universal and High Definition Lit and Unlit are.");
		}
	}

	[Test]
	public async Task EvidenceTheDetectorDoesNotConfirmIsAFailureWithItsReason()
	{
		IShader shader = DecompiledShaderExporterTests.CreateShader();

		ShaderGraphReconstructionResult result = new UniversalShaderGraphReconstructor().Reconstruct(shader, DecompiledShaderExporterTests.Result(DecompilationStatus.Ok, "text"), new ShaderGraphOrigin("custom mark", string.Empty));

		using (Assert.Multiple())
		{
			await Assert.That(result.Status).IsEqualTo(DecompilationStatus.Failed);
			await Assert.That(result.Reasons.Single()).IsEqualTo("The shader has Shader Graph evidence (custom mark), but it is not a graph this reconstructor recognizes.");
		}
	}
}
