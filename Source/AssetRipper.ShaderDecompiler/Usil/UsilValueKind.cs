namespace AssetRipper.ShaderDecompiler.Usil;

/// <summary>
/// The HLSL scalar type a value is stored as or read as.
/// </summary>
/// <remarks>
/// Registers are untyped in DXBC, so the decompiler keeps every register as float4 and reinterprets the bits with
/// <c>asint</c>, <c>asuint</c> and <c>asfloat</c> where an instruction reads or writes another type. That keeps integer and
/// bitwise results exact, which numeric conversions would not.
/// </remarks>
internal enum UsilValueKind
{
	/// <summary>
	/// A 32-bit float.
	/// </summary>
	Float,

	/// <summary>
	/// A signed 32-bit integer.
	/// </summary>
	Int,

	/// <summary>
	/// An unsigned 32-bit integer.
	/// </summary>
	UInt,

	/// <summary>
	/// A boolean, as stored in a constant buffer or produced by a comparison.
	/// </summary>
	Bool,
}
