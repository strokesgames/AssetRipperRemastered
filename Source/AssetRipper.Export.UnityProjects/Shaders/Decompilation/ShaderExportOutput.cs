namespace AssetRipper.Export.UnityProjects.Shaders.Decompilation;

/// <summary>
/// What was written for a shader when shader decompilation is on.
/// </summary>
public enum ShaderExportOutput
{
	/// <summary>
	/// ShaderLab with HLSL decompiled from the shader's programs.
	/// </summary>
	Decompiled,
	/// <summary>
	/// The dummy shader, because the shader could not be decompiled.
	/// </summary>
	DummyFallback,
	/// <summary>
	/// The source text that the shader asset holds, written as it is.
	/// </summary>
	Source,
	/// <summary>
	/// The compute shader asset written as before (a YAML asset), because its kernels could not be decompiled.
	/// </summary>
	AssetFallback,
}
