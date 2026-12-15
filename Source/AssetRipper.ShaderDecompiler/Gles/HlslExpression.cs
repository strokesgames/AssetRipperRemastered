namespace AssetRipper.ShaderDecompiler.Gles;

/// <summary>
/// A translated expression: HLSL text with its precedence and GLSL type.
/// </summary>
/// <param name="Text">The HLSL text.</param>
/// <param name="Precedence">The precedence of the outermost operator, see <see cref="HlslPrecedence"/>.</param>
/// <param name="Type">The GLSL type of the value.</param>
internal readonly record struct HlslExpression(string Text, int Precedence, GlslType Type)
{
	/// <summary>
	/// The text, parenthesized when its precedence is below <paramref name="minimum"/>.
	/// </summary>
	public string At(int minimum)
	{
		return Precedence < minimum ? $"({Text})" : Text;
	}

	/// <summary>
	/// A primary expression, such as a call.
	/// </summary>
	public static HlslExpression Primary(string text, GlslType type)
	{
		return new(text, HlslPrecedence.Primary, type);
	}
}
