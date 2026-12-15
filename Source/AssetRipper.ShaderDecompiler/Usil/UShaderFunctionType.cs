namespace AssetRipper.ShaderDecompiler.Usil;

/// <summary>
/// The kind of function a <see cref="UShaderProgram"/> becomes.
/// </summary>
internal enum UShaderFunctionType
{
	Unknown,
	Vertex,
	Fragment,
	Compute,
	Geometry,
	Hull,
	Domain,
}
