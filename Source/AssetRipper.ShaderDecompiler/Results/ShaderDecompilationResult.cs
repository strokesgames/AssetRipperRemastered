using AssetRipper.SourceGenerated.Extensions.Enums.Shader;

namespace AssetRipper.ShaderDecompiler.Results;

/// <summary>
/// The result of decompiling a shader: the ShaderLab text and a report per pass.
/// </summary>
public sealed class ShaderDecompilationResult
{
	/// <summary>
	/// Creates a result.
	/// </summary>
	public ShaderDecompilationResult(string shaderName)
	{
		ShaderName = shaderName;
	}

	/// <summary>
	/// The shader name.
	/// </summary>
	public string ShaderName { get; }

	/// <summary>
	/// The platform that was decompiled.
	/// </summary>
	public GPUPlatform Platform { get; set; } = GPUPlatform.Unknown;

	/// <summary>
	/// The platforms the shader has blobs for.
	/// </summary>
	public List<GPUPlatform> AvailablePlatforms { get; } = [];

	/// <summary>
	/// The overall outcome.
	/// </summary>
	public DecompilationStatus Status { get; set; } = DecompilationStatus.Ok;

	/// <summary>
	/// Why the shader is partial or failed.
	/// </summary>
	public List<string> Reasons { get; } = [];

	/// <summary>
	/// The passes.
	/// </summary>
	public List<PassReport> Passes { get; } = [];

	/// <summary>
	/// The ShaderLab text, or empty when decompilation failed before any output.
	/// </summary>
	public string Text { get; set; } = string.Empty;
}
