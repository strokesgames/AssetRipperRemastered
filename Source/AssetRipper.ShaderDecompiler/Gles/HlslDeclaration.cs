namespace AssetRipper.ShaderDecompiler.Gles;

/// <summary>
/// One resource declaration of the output: a constant buffer, loose uniform, texture, sampler or struct type.
/// </summary>
/// <param name="Kind">The declaration kind.</param>
/// <param name="Name">The declared name.</param>
/// <param name="Text">The declaration, without indentation, one line per element; multi-line declarations use \n.</param>
/// <param name="Identifiers">Every name the declaration introduces: the name itself and, for a constant buffer, its members.</param>
internal sealed record class HlslDeclaration(HlslDeclarationKind Kind, string Name, string Text, IReadOnlyList<string> Identifiers)
{
	/// <summary>
	/// Whether <paramref name="other"/> declares the same thing in the same way.
	/// </summary>
	public bool IsSameAs(HlslDeclaration other)
	{
		return Kind == other.Kind && string.Equals(Name, other.Name, StringComparison.Ordinal) && string.Equals(Text, other.Text, StringComparison.Ordinal);
	}
}
