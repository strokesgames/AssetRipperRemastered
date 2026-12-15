namespace AssetRipper.ShaderDecompiler.Gles;

/// <summary>
/// A struct type of the GLSL source and how its members are written in HLSL.
/// </summary>
/// <param name="Name">The struct name, the same in both languages.</param>
/// <param name="Members">The members by GLSL name, in declaration order.</param>
internal sealed record class GlslStructInfo(string Name, IReadOnlyList<GlslSymbol> Members)
{
	/// <summary>
	/// Finds a member by its GLSL name.
	/// </summary>
	public GlslSymbol? Find(string name)
	{
		return Members.FirstOrDefault(m => string.Equals(m.Name, name, StringComparison.Ordinal));
	}
}
