using AssetRipper.ShaderDecompiler.Reconstruction;
using AssetRipper.SourceGenerated.Classes.ClassID_48;
using AssetRipper.SourceGenerated.Subclasses.SerializedCustomEditorForRenderPipeline;

namespace AssetRipper.Tests.ShaderRecovery;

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
}
