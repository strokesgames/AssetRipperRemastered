namespace AssetRipper.ShaderDecompiler.Reconstruction;

/// <summary>
/// The Shader Graph reconstructor the export uses.
/// </summary>
/// <remarks>
/// The decompiler itself does not rebuild graphs. A Shader Graph module installs its reconstructor here once, before the
/// export starts; while none is installed, Shader Graph reconstruction reports every Shader Graph shader as unavailable.
/// </remarks>
public static class ShaderGraphReconstruction
{
	/// <summary>
	/// The installed reconstructor, or null.
	/// </summary>
	public static IShaderGraphReconstructor? Reconstructor { get; set; }
}
