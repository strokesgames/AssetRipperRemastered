namespace AssetRipper.ShaderDecompiler.Gles;

/// <summary>
/// The kind of a <see cref="GlslToken"/>.
/// </summary>
internal enum GlslTokenKind
{
	/// <summary>
	/// An identifier or keyword.
	/// </summary>
	Identifier,
	/// <summary>
	/// An integer literal, with an optional u suffix.
	/// </summary>
	IntLiteral,
	/// <summary>
	/// A floating-point literal.
	/// </summary>
	FloatLiteral,
	/// <summary>
	/// An operator or punctuation mark.
	/// </summary>
	Punctuator,
	/// <summary>
	/// The end of the source.
	/// </summary>
	End,
}
