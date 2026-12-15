namespace AssetRipper.ShaderDecompiler.Gles;

/// <summary>
/// A GLSL token.
/// </summary>
/// <param name="Kind">The token kind.</param>
/// <param name="Text">The token text.</param>
/// <param name="Line">The 1-based source line, for messages.</param>
internal readonly record struct GlslToken(GlslTokenKind Kind, string Text, int Line)
{
	/// <summary>
	/// Whether the token is the punctuator or identifier <paramref name="text"/>.
	/// </summary>
	public bool Is(string text)
	{
		return Kind is GlslTokenKind.Punctuator or GlslTokenKind.Identifier && string.Equals(Text, text, StringComparison.Ordinal);
	}
}
