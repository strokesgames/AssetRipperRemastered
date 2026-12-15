using AssetRipper.IO.Files;
using AssetRipper.ShaderDecompiler;
using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.ShaderDecompiler.Metal;
using AssetRipper.ShaderDecompiler.Results;
using AssetRipper.ShaderDecompiler.ShaderLab;
using AssetRipper.ShaderDecompiler.Validation;
using AssetRipper.SourceGenerated.Classes.ClassID_48;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader;
using AssetRipper.SourceGenerated.Subclasses.SerializedShader;

namespace AssetRipper.Tests.ShaderDecompiler.Metal;

/// <summary>
/// Tests for decompiling the Metal programs of a whole pass, from the platform blob to the HLSL program and its report.
/// </summary>
internal class MetalPassProgramWriterTests
{
	[Test]
	public async Task CombiningFailureFailsEveryVariantOfTheBranchWithStubs()
	{
		string fragment = MetalTestShaders.Fragment(string.Empty, "    output.SV_Target0 = float4(input.TEXCOORD0.xy, 0.0, 1.0);");
		// A hull program with a keyword adds a variant whose vertex and fragment programs are those of the first variant, so both
		// variants share one branch.
		IShader shader = MetalTestShaders.CreateShader(BuildTarget.iOS,
		[
			(ShaderType.Vertex, MetalTestShaders.PassThroughVertex, []),
			(ShaderType.Fragment, fragment, []),
			(ShaderType.Hull, MetalTestShaders.PassThroughVertex, ["_TESSELLATION"]),
		]);
		ISerializedShader parsedForm = shader.ParsedForm!;
		MetalPassProgramWriter writer = new(parsedForm, parsedForm.SubShaders[0].Passes[0], ShaderPlatformBlob.Decompress(shader, 0), MetalTestShaders.Unity2022, BuildTarget.iOS, new ShaderDecompilerOptions());
		writer.CreateWriter = static (_, _, _, _) => throw new InvalidOperationException("Unexpected declaration shape.");
		PassReport pass = new(0, 0, "Pass", string.Empty);

		writer.Write(new IndentedTextBuilder(), pass);

		using (Assert.Multiple())
		{
			await Assert.That(pass.HlslProgram.Split("#if DECOMPILED_VARIANT == ").Length).IsEqualTo(2);
			await Assert.That(pass.Variants.Count(v => v.Emitted)).IsEqualTo(2);
			await Assert.That(pass.Status).IsEqualTo(DecompilationStatus.Failed);
			await Assert.That(pass.HlslProgram).Contains("// ERROR: Writing HLSL failed: InvalidOperationException: Unexpected declaration shape.");
			await Assert.That(pass.HlslProgram).Contains("float4 vert() : SV_POSITION");
			await Assert.That(pass.HlslProgram).Contains("float4 frag() : SV_Target");
			foreach (VariantReport variant in pass.Variants)
			{
				await Assert.That(variant.Status).IsEqualTo(DecompilationStatus.Failed).Because(string.Join(" ", variant.Keywords));
				await Assert.That(variant.Stages.Select(s => s.Status)).IsEquivalentTo([DecompilationStatus.Failed, DecompilationStatus.Failed]);
				await Assert.That(variant.Reasons).Contains("Writing HLSL failed: InvalidOperationException: Unexpected declaration shape.");
			}
			if (D3DShaderCompiler.IsAvailable)
			{
				foreach (VariantReport variant in pass.Variants)
				{
					foreach (StageReport stage in variant.Stages)
					{
						D3DCompileResult compiled = D3DShaderCompiler.Compile(pass.HlslProgram, stage.EntryPoint, stage.Profile, variant.Defines);
						await Assert.That(compiled.Success).IsTrue().Because($"{string.Join(" ", variant.Keywords)} {stage.Stage}: {compiled.Messages}");
					}
				}
			}
		}
	}
}
