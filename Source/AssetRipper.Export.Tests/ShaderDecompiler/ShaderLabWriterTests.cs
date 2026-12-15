using AssetRipper.Primitives;
using AssetRipper.ShaderDecompiler;
using AssetRipper.ShaderDecompiler.Results;
using AssetRipper.SourceGenerated;
using AssetRipper.SourceGenerated.Classes.ClassID_48;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Subclasses.SerializedCustomEditorForRenderPipeline;
using AssetRipper.SourceGenerated.Subclasses.SerializedShader;
using AssetRipper.SourceGenerated.Subclasses.SerializedShaderDependency;

namespace AssetRipper.Export.Tests.ShaderDecompiler;

/// <summary>
/// Tests for the shader-level ShaderLab commands.
/// </summary>
internal class ShaderLabWriterTests
{
	[Test]
	public async Task RenderPipelineEditorsAndDependenciesAreKept()
	{
		IShader shader = AssetCreator.CreateCollection(new UnityVersion(2022, 3, 62)).CreateShader();
		ISerializedShader parsedForm = shader.ParsedForm!;
		parsedForm.Name = "Custom/Example";
		parsedForm.CustomEditorName = "ExampleEditor";
		ISerializedCustomEditorForRenderPipeline editor = parsedForm.CustomEditorForRenderPipelines!.AddNew();
		editor.CustomEditorName = "ExampleUrpEditor";
		editor.RenderPipelineType = "UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset";
		ISerializedShaderDependency dependency = parsedForm.Dependencies.AddNew();
		dependency.From = "BaseMapShader";
		dependency.To = "Custom/ExampleBase";

		ShaderDecompilationResult result = ShaderDecompilation.Decompile(shader);

		using (Assert.Multiple())
		{
			await Assert.That(result.Text).Contains("CustomEditor \"ExampleEditor\"");
			await Assert.That(result.Text).Contains("CustomEditorForRenderPipeline \"ExampleUrpEditor\" \"UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset\"");
			await Assert.That(result.Text).Contains("Dependency \"BaseMapShader\" = \"Custom/ExampleBase\"");
		}
	}
}
