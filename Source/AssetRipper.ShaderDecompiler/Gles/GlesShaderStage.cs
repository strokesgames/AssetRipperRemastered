namespace AssetRipper.ShaderDecompiler.Gles;

/// <summary>
/// A stage of a GLSL program.
/// </summary>
internal enum GlesShaderStage
{
	/// <summary>
	/// The vertex stage, the <c>VERTEX</c> section of Unity's program text.
	/// </summary>
	Vertex,
	/// <summary>
	/// The fragment stage, the <c>FRAGMENT</c> section of Unity's program text.
	/// </summary>
	Fragment,
	/// <summary>
	/// A compute kernel, the whole text of a compute shader's kernel program.
	/// </summary>
	Compute,
}
