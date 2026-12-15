using AssetRipper.ShaderDecompiler.ShaderGraph;

namespace AssetRipper.ShaderDecompiler.Reconstruction;

/// <summary>
/// The Shader Graph reconstructor the export uses.
/// </summary>
/// <remarks>
/// The default is <see cref="UniversalShaderGraphReconstructor"/>. While it is set to null, Shader Graph reconstruction
/// reports every Shader Graph shader as unavailable.
/// </remarks>
public static class ShaderGraphReconstructorRegistry
{
	/// <summary>
	/// The installed reconstructor, or null.
	/// </summary>
	public static IShaderGraphReconstructor? Reconstructor { get; set; } = new UniversalShaderGraphReconstructor();
}
