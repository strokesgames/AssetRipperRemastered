using AssetRipper.ShaderDecompiler.Gles;
using AssetRipper.ShaderDecompiler.Validation;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Gles;

/// <summary>
/// Compiles a translated GLSL program with the Direct3D compiler, at the shader model the translation asks for.
/// </summary>
internal static class GlesTestCompiler
{
	/// <summary>
	/// Compiles the vertex and fragment entry points of <paramref name="program"/>.
	/// </summary>
	public static (D3DCompileResult Vertex, D3DCompileResult Fragment) Compile(GlesTranslatedProgram program)
	{
		string source = GlesTestPrograms.ToSource(program);
		string model = program.NeedsShaderModel5 ? "5_0" : "4_0";
		return (D3DShaderCompiler.Compile(source, "vert", $"vs_{model}", []), D3DShaderCompiler.Compile(source, "frag", $"ps_{model}", []));
	}

	/// <summary>
	/// Asserts that both entry points compile, when the Direct3D compiler is available.
	/// </summary>
	public static async Task AssertCompiles(GlesTranslatedProgram program)
	{
		if (!D3DShaderCompiler.IsAvailable)
		{
			return;
		}
		(D3DCompileResult vertex, D3DCompileResult fragment) = Compile(program);
		await Assert.That(vertex.Success).IsTrue().Because(vertex.Messages);
		await Assert.That(fragment.Success).IsTrue().Because(fragment.Messages);
	}
}
