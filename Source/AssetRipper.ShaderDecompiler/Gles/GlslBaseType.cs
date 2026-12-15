namespace AssetRipper.ShaderDecompiler.Gles;

/// <summary>
/// The component type of a GLSL type.
/// </summary>
internal enum GlslBaseType
{
	/// <summary>
	/// The return type of functions without a value.
	/// </summary>
	Void,
	/// <summary>
	/// bool, bvecN.
	/// </summary>
	Bool,
	/// <summary>
	/// int, ivecN.
	/// </summary>
	Int,
	/// <summary>
	/// uint, uvecN.
	/// </summary>
	UInt,
	/// <summary>
	/// float, vecN, matN.
	/// </summary>
	Float,
	/// <summary>
	/// A combined texture and sampler, such as sampler2D.
	/// </summary>
	Sampler,
	/// <summary>
	/// A user-defined struct.
	/// </summary>
	Struct,
	/// <summary>
	/// An image (a texture read and written without a sampler), such as image2D.
	/// </summary>
	Image,
}
