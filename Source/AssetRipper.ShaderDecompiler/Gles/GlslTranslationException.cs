namespace AssetRipper.ShaderDecompiler.Gles;

/// <summary>
/// Thrown when GLSL source cannot be parsed or uses something the HLSL translation does not support.
/// </summary>
internal sealed class GlslTranslationException : Exception
{
	/// <summary>
	/// Creates the exception.
	/// </summary>
	public GlslTranslationException(string message) : base(message)
	{
	}
}
