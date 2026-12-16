using AssetRipper.ShaderDecompiler.Gles;
using System.Text;

namespace AssetRipper.ShaderDecompiler.Compute;

/// <summary>
/// Converts OpenGL ES 3 and OpenGL Core kernels: the GLSL text of each kernel is translated by
/// <see cref="GlesKernelTranslator"/>.
/// </summary>
/// <remarks>
/// <para>
/// Views keep the u# register of their binding, which is the register Unity's OpenGL compiler numbered them by, and textures
/// and buffers get their t# registers from the order of the binding indices Unity records (see <see cref="ComputeTextRegisters"/>).
/// <c>CGlobals</c>, the kernel's part of <c>$Globals</c>, becomes loose uniforms. A combined sampler of a texture and an inline
/// sampler, which HLSLcc names <c>&lt;texture&gt;TEX_with_SMP&lt;sampler&gt;</c>, samples the texture with the inline sampler.
/// </para>
/// <para>
/// OpenGL keeps its own conventions in the code, as in shader programs (see <see cref="GlesProgramTranslator"/>); a kernel has no
/// vertex position, so none of them is converted.
/// </para>
/// </remarks>
internal sealed class GlesComputeKernelBackend : IComputeKernelBackend
{
	/// <inheritdoc/>
	public bool Supports(int renderer)
	{
		return renderer is ComputeRenderer.OpenGLES3 or ComputeRenderer.OpenGLCore;
	}

	/// <inheritdoc/>
	public ComputeConvertedKernel Convert(ComputeKernelSource kernel, ComputeKernelProgram program)
	{
		string source = ReadSource(program.Code);
		GlesTranslationOptions options = new([.. program.Parameters.ConstantBuffers.Select(b => b.Name)], []);
		GlesTranslatedKernel translated = GlesKernelTranslator.Translate(source, kernel.Name, program.ThreadGroupSize, options);
		List<ComputeTextDeclaration> declarations = [.. translated.Declarations.Select(ToTextDeclaration)];
		foreach ((string name, string text) in translated.GroupShared)
		{
			declarations.Add(new ComputeTextDeclaration(ComputeTextDeclarationKind.GroupShared, name, text, [name]));
		}
		Dictionary<string, int> shaderResources = ComputeTextRegisters.RankShaderResources(
			program.Parameters.Textures.Select(t => (t.Name, t.Index)), program.Parameters.Buffers.Select(b => (b.Name, b.Index)));
		return new TextComputeKernel(ComputeTextRegisters.Apply(declarations, shaderResources), ComputeTextJumps.Flatten(translated.Lines), [], translated.Issues, [], "cs_5_0");
	}

	/// <summary>
	/// The GLSL text of a kernel, without the terminating zeros Unity stores.
	/// </summary>
	/// <exception cref="GlslTranslationException">The code holds no text.</exception>
	public static string ReadSource(byte[] code)
	{
		int end = code.Length;
		while (end > 0 && code[end - 1] == 0)
		{
			end--;
		}
		string source = Encoding.UTF8.GetString(code, 0, end);
		if (source.Length == 0 || source.Contains('\0'))
		{
			throw new GlslTranslationException("The kernel has no GLSL text.");
		}
		return source;
	}

	/// <summary>
	/// The compute shader form of a GLSL translation's declaration.
	/// </summary>
	public static ComputeTextDeclaration ToTextDeclaration(HlslDeclaration declaration)
	{
		ComputeTextDeclarationKind kind = declaration.Kind switch
		{
			HlslDeclarationKind.StructType => ComputeTextDeclarationKind.StructType,
			HlslDeclarationKind.ConstantBuffer => ComputeTextDeclarationKind.ConstantBuffer,
			HlslDeclarationKind.Global => ComputeTextDeclarationKind.Global,
			HlslDeclarationKind.Sampler => ComputeTextDeclarationKind.Sampler,
			_ => ComputeTextDeclarationKind.Resource,
		};
		return new ComputeTextDeclaration(kind, declaration.Name, declaration.Text, declaration.Identifiers);
	}
}
