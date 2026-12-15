using AssetRipper.ShaderDecompiler.Results;

namespace AssetRipper.Tools.ShaderDecompilerTester;

/// <summary>
/// The decompilation and compile results of one shader asset.
/// </summary>
/// <param name="Result">The decompiler's result.</param>
/// <param name="Collection">The asset collection the shader came from.</param>
/// <param name="PathId">The shader's path ID.</param>
/// <param name="File">The written file, relative to the output folder.</param>
/// <param name="Seconds">The decompilation time.</param>
internal sealed record class ShaderTestResult(ShaderDecompilationResult Result, string Collection, long PathId, string File, double Seconds)
{
	/// <summary>
	/// The compile results per variant.
	/// </summary>
	public Dictionary<VariantReport, List<CompileResult>> Compiles { get; } = [];
}
