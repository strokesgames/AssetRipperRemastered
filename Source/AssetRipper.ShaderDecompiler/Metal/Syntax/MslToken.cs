namespace AssetRipper.ShaderDecompiler.Metal.Syntax;

/// <summary>
/// The kind of an MSL token.
/// </summary>
internal enum MslTokenKind
{
	/// <summary>
	/// An identifier or keyword.
	/// </summary>
	Identifier,
	/// <summary>
	/// An integer or floating point literal.
	/// </summary>
	Number,
	/// <summary>
	/// An operator or punctuation, such as <c>+=</c> or <c>{</c>.
	/// </summary>
	Punctuator,
	/// <summary>
	/// The end of the input.
	/// </summary>
	End,
}

/// <summary>
/// One token of MSL source.
/// </summary>
/// <param name="Kind">The token kind.</param>
/// <param name="Text">The token text.</param>
/// <param name="Line">The 1-based source line, for error messages.</param>
internal readonly record struct MslToken(MslTokenKind Kind, string Text, int Line)
{
	/// <summary>
	/// Whether the token is the punctuator <paramref name="text"/>.
	/// </summary>
	public bool IsPunctuator(string text)
	{
		return Kind == MslTokenKind.Punctuator && string.Equals(Text, text, StringComparison.Ordinal);
	}

	/// <summary>
	/// Whether the token is the identifier or keyword <paramref name="text"/>.
	/// </summary>
	public bool IsIdentifier(string text)
	{
		return Kind == MslTokenKind.Identifier && string.Equals(Text, text, StringComparison.Ordinal);
	}

	/// <inheritdoc/>
	public override string ToString()
	{
		return Kind == MslTokenKind.End ? "end of input" : $"'{Text}' (line {Line})";
	}
}
