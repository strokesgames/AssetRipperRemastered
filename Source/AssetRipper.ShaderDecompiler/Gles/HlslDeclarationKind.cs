namespace AssetRipper.ShaderDecompiler.Gles;

/// <summary>
/// The kind of a resource declaration, which also orders the declarations in the output.
/// </summary>
internal enum HlslDeclarationKind
{
	/// <summary>
	/// A struct type used by a constant buffer.
	/// </summary>
	StructType,
	/// <summary>
	/// A named constant buffer.
	/// </summary>
	ConstantBuffer,
	/// <summary>
	/// A loose uniform, which Unity puts in $Globals.
	/// </summary>
	Global,
	/// <summary>
	/// A texture.
	/// </summary>
	Texture,
	/// <summary>
	/// A sampler state.
	/// </summary>
	Sampler,
}
