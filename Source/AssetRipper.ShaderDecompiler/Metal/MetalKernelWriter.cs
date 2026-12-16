using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.ShaderDecompiler.Metal.Syntax;
using System.Globalization;

namespace AssetRipper.ShaderDecompiler.Metal;

/// <summary>
/// Writes a translated Metal compute kernel (see <see cref="MslStageTranslator.TranslateKernel"/>) as an HLSL compute function
/// with its declarations, for a compute shader's source.
/// </summary>
/// <remarks>
/// <para>
/// Metal sets the threadgroup size when a kernel is dispatched, so the size comes from Unity's kernel data
/// (see <see cref="UnityMetalKernel"/>) and becomes the function's <c>[numthreads]</c>.
/// </para>
/// <para>
/// Each construct the translation lists in <see cref="MetalStageTranslation.Unsupported"/> is written as an <c>// ERROR:</c>
/// line before the declarations; a kernel with any of them is only partially decompiled.
/// </para>
/// </remarks>
internal static class MetalKernelWriter
{
	/// <summary>
	/// The constant that holds the threadgroup size, for kernels that read it.
	/// </summary>
	public const string ThreadGroupSizeName = "mtl_ThreadGroupSize";

	/// <summary>
	/// Reads, translates and writes the Metal code of one kernel of a compute shader.
	/// </summary>
	/// <param name="code">The kernel's code, see <see cref="UnityMetalKernel"/>.</param>
	/// <param name="functionName">The HLSL function name, which is the kernel name of the compute shader.</param>
	/// <param name="recordedThreadGroupSize">The threadgroup size Unity records for the kernel, used when the code has none.</param>
	/// <param name="parameters">Unity's parameters of the kernel, or null.</param>
	/// <returns>The HLSL lines and the translation, whose <see cref="MetalStageTranslation.Unsupported"/> lists what is missing.</returns>
	/// <exception cref="MetalProgramException">The code cannot be read or has no kernel.</exception>
	/// <exception cref="MslSyntaxException">The source cannot be parsed.</exception>
	public static (List<string> Lines, MetalStageTranslation Translation) Decompile(byte[] code, string functionName, IReadOnlyList<int>? recordedThreadGroupSize, ShaderParameters? parameters)
	{
		UnityMetalKernel kernel = UnityMetalKernel.Read(code, recordedThreadGroupSize);
		MetalStageTranslation translation = MslStageTranslator.TranslateKernel(MslParser.Parse(kernel.Source), UnityMetalKernel.EntryPoint, parameters);
		return (Write(translation, functionName, kernel.ThreadGroupSize), translation);
	}

	/// <summary>
	/// Writes <paramref name="kernel"/> as the compute function <paramref name="functionName"/>.
	/// </summary>
	/// <param name="kernel">The translated kernel.</param>
	/// <param name="functionName">The HLSL function name, which is the kernel name of the compute shader.</param>
	/// <param name="threadGroupSize">The threadgroup size: up to three dimensions, missing ones are 1.</param>
	/// <returns>The <c>// ERROR:</c> lines of the untranslated constructs, the declarations and the function, one line each.</returns>
	/// <exception cref="MetalProgramException">The translation is not of a kernel.</exception>
	public static List<string> Write(MetalStageTranslation kernel, string functionName, IReadOnlyList<int> threadGroupSize)
	{
		CheckKernel(kernel);
		List<string> lines = GetErrorLines(kernel);
		foreach (MetalDeclaration declaration in kernel.Declarations.OrderBy(d => (int)d.Kind))
		{
			lines.AddRange(declaration.Lines);
		}
		lines.AddRange(GetFunctionLines(kernel, functionName, threadGroupSize));
		return lines;
	}

	/// <summary>
	/// Writes <paramref name="kernel"/> as the compute function <paramref name="functionName"/> without its declarations, for a
	/// compute shader that declares them itself.
	/// </summary>
	/// <param name="kernel">The translated kernel.</param>
	/// <param name="functionName">The HLSL function name, which is the kernel name of the compute shader.</param>
	/// <param name="threadGroupSize">The threadgroup size: up to three dimensions, missing ones are 1.</param>
	/// <returns>The <c>// ERROR:</c> lines of the untranslated constructs and the function, one line each.</returns>
	/// <exception cref="MetalProgramException">The translation is not of a kernel.</exception>
	public static List<string> WriteFunction(MetalStageTranslation kernel, string functionName, IReadOnlyList<int> threadGroupSize)
	{
		CheckKernel(kernel);
		List<string> lines = GetErrorLines(kernel);
		lines.AddRange(GetFunctionLines(kernel, functionName, threadGroupSize));
		return lines;
	}

	private static void CheckKernel(MetalStageTranslation kernel)
	{
		if (kernel.Input is not null || kernel.Output is not null)
		{
			throw new MetalProgramException("The kernel has a stage input or output, as Metal tessellation kernels do; it is not a compute kernel.");
		}
	}

	private static List<string> GetErrorLines(MetalStageTranslation kernel)
	{
		List<string> lines = [];
		foreach (string construct in kernel.Unsupported)
		{
			lines.Add($"// ERROR: the kernel's {construct.ReplaceLineEndings(" ")} is not translated.");
		}
		return lines;
	}

	private static List<string> GetFunctionLines(MetalStageTranslation kernel, string functionName, IReadOnlyList<int> threadGroupSize)
	{
		string size = string.Join(", ", Enumerable.Range(0, 3).Select(i => (i < threadGroupSize.Count ? Math.Max(threadGroupSize[i], 1) : 1).ToString(CultureInfo.InvariantCulture)));
		List<string> lines = [];
		if (kernel.Prologue.Any(l => l.Contains(ThreadGroupSizeName, StringComparison.Ordinal)))
		{
			lines.Add($"static const uint3 {ThreadGroupSizeName} = uint3({size});");
		}
		foreach (string note in kernel.Notes.Concat(kernel.Assumptions))
		{
			lines.Add($"// Note: {note}");
		}
		lines.Add($"[numthreads({size})]");
		lines.Add($"void {functionName}({string.Join(", ", kernel.SpecialParameters.Select(p => $"{p.Type} {p.Name} : {p.Semantic}"))})");
		lines.Add("{");
		lines.AddRange(kernel.Prologue.Select(l => "\t" + l));
		lines.AddRange(kernel.Body.Select(l => "\t" + l));
		lines.Add("}");
		return lines;
	}
}
