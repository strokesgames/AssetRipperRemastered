namespace AssetRipper.ShaderDecompiler.Gles;

/// <summary>
/// A member of an entry point struct (appdata, v2f or fout), or a system-value parameter.
/// </summary>
/// <param name="Name">The member name.</param>
/// <param name="Type">The HLSL type.</param>
/// <param name="Semantic">The semantic.</param>
/// <param name="Modifier">Interpolation modifiers, or empty.</param>
internal sealed record class GlesStructMember(string Name, string Type, string Semantic, string Modifier)
{
	/// <summary>
	/// The member declaration without indentation, such as <c>nointerpolation uint texcoord3 : TEXCOORD3;</c>.
	/// </summary>
	public string Declaration => Modifier.Length > 0 ? $"{Modifier} {Type} {Name} : {Semantic};" : $"{Type} {Name} : {Semantic};";

	/// <summary>
	/// The declaration as a function parameter, such as <c>bool facing : SV_IsFrontFace</c>.
	/// </summary>
	public string Parameter => $"{Type} {Name} : {Semantic}";
}
