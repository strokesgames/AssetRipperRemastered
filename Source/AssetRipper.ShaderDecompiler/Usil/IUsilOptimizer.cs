using AssetRipper.ShaderDecompiler.Blobs;

namespace AssetRipper.ShaderDecompiler.Usil;

/// <summary>
/// A pass over a <see cref="UShaderProgram"/> that attaches metadata, fixes or simplifies instructions.
/// </summary>
internal interface IUsilOptimizer
{
	/// <summary>
	/// Runs the pass.
	/// </summary>
	/// <returns>True when the program changed.</returns>
	bool Run(UShaderProgram shader, ShaderParameters shaderParameters);
}
