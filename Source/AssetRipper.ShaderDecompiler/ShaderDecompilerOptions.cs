using AssetRipper.SourceGenerated.Extensions.Enums.Shader;

namespace AssetRipper.ShaderDecompiler;

/// <summary>
/// Options for <see cref="ShaderDecompilation"/>.
/// </summary>
public sealed class ShaderDecompilerOptions
{
	/// <summary>
	/// The platform to decompile, or null to pick the best one the shader has.
	/// </summary>
	public GPUPlatform? Platform { get; set; }

	/// <summary>
	/// The maximum number of variants written per pass. 0 writes every variant.
	/// </summary>
	public int MaxVariantsPerPass { get; set; }
}
