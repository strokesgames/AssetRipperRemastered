using System.Text;

namespace AssetRipper.ShaderDecompiler.ShaderGraph.Graph;

/// <summary>
/// Name helpers for graph elements and generated HLSL.
/// </summary>
internal static class GraphNames
{
	/// <summary>
	/// The reference name Shader Graph would generate from a display name: an underscore, then the name with every character
	/// that is not a letter, digit or underscore replaced by an underscore.
	/// </summary>
	public static string DefaultReferenceName(string displayName)
	{
		return "_" + Sanitize(displayName);
	}

	/// <summary>
	/// <paramref name="name"/> as an HLSL identifier: letters, digits and underscores, not starting with a digit.
	/// </summary>
	public static string Sanitize(string name)
	{
		StringBuilder builder = new(name.Length);
		foreach (char c in name)
		{
			builder.Append(char.IsAsciiLetterOrDigit(c) || c == '_' ? c : '_');
		}
		if (builder.Length == 0 || char.IsAsciiDigit(builder[0]))
		{
			builder.Insert(0, '_');
		}
		return builder.ToString();
	}

	/// <summary>
	/// A name for a Custom Function port from a property reference name: without leading underscores, so it can neither collide
	/// with the property itself (which may be a macro under DOTS instancing) nor start with a digit.
	/// </summary>
	public static string PortName(string referenceName)
	{
		string trimmed = Sanitize(referenceName).TrimStart('_');
		if (trimmed.Length == 0 || char.IsAsciiDigit(trimmed[0]))
		{
			trimmed = "P" + trimmed;
		}
		return trimmed;
	}
}
