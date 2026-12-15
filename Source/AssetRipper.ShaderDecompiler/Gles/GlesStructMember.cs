using System.Globalization;

namespace AssetRipper.ShaderDecompiler.Gles;

/// <summary>
/// A member of an entry point struct (appdata, v2f or fout), or a system-value parameter.
/// </summary>
/// <param name="Name">The member name.</param>
/// <param name="Type">The HLSL type.</param>
/// <param name="Semantic">The semantic.</param>
/// <param name="Modifier">Interpolation modifiers, or empty.</param>
/// <param name="ArrayLength">The length of an array member, whose elements take consecutive semantic indices, or 0.</param>
internal sealed record class GlesStructMember(string Name, string Type, string Semantic, string Modifier, int ArrayLength = 0)
{
	/// <summary>
	/// The member declaration without indentation, such as <c>nointerpolation uint texcoord3 : TEXCOORD3;</c>.
	/// </summary>
	public string Declaration
	{
		get
		{
			string suffix = ArrayLength > 0 ? string.Create(CultureInfo.InvariantCulture, $"[{ArrayLength}]") : string.Empty;
			return Modifier.Length > 0 ? $"{Modifier} {Type} {Name}{suffix} : {Semantic};" : $"{Type} {Name}{suffix} : {Semantic};";
		}
	}

	/// <summary>
	/// The declaration as a function parameter, such as <c>bool facing : SV_IsFrontFace</c>.
	/// </summary>
	public string Parameter => $"{Type} {Name} : {Semantic}";
}
