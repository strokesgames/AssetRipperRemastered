using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.ShaderDecompiler.Programs;

namespace AssetRipper.ShaderDecompiler.Compute;

/// <summary>
/// One kernel of a compute shader on one renderer, with the compiled programs of its keyword variants.
/// </summary>
/// <param name="Index">The kernel's position in the shader, which names its kernel macro.</param>
/// <param name="Name">The kernel name, which is the name of its function.</param>
/// <param name="Programs">The distinct programs of the kernel, each with the keyword sets that select it.</param>
/// <param name="LocalKeywords">The kernel's local keywords; its other keywords are global.</param>
/// <param name="KeywordOrder">The kernel's keywords in their declaration order.</param>
internal sealed record class ComputeKernelSource(int Index, string Name, IReadOnlyList<ComputeKernelProgram> Programs, IReadOnlySet<string> LocalKeywords, IReadOnlyList<string> KeywordOrder);

/// <summary>
/// One compiled program of a kernel.
/// </summary>
/// <param name="Code">The program: a DXBC or DXIL container on Direct3D.</param>
/// <param name="Parameters">The constant buffers, resources and samplers it binds, by name and register.</param>
/// <param name="KeywordSets">The keyword sets that select this program.</param>
/// <param name="ThreadGroupSize">The thread group size Unity recorded, or empty.</param>
internal sealed record class ComputeKernelProgram(byte[] Code, ShaderParameters Parameters, IReadOnlyList<ShaderKeywordSet> KeywordSets, IReadOnlyList<int> ThreadGroupSize)
{
	/// <summary>
	/// The keyword set with the fewest keywords, which names the program.
	/// </summary>
	public ShaderKeywordSet DefaultKeywords => KeywordSets.Count == 0 ? ShaderKeywordSet.Empty : KeywordSets.MinBy(k => k.Count)!;
}
