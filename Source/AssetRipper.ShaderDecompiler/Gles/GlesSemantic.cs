using System.Globalization;

namespace AssetRipper.ShaderDecompiler.Gles;

/// <summary>
/// An HLSL semantic recovered from a GLSL interface variable name, with the struct member name the output uses for it.
/// </summary>
/// <remarks>
/// Unity's compilers name interface variables after the original semantic: <c>in_POSITION0</c> and <c>in_var_TEXCOORD0</c> (vertex
/// inputs), <c>vs_TEXCOORD1</c> (varyings), <c>SV_Target0</c> and <c>out_var_SV_Target</c> (fragment outputs). The older hlsl2glsl
/// compiler names vertex inputs after the fixed-function attributes instead (<c>_glesVertex</c>, <c>_glesMultiTexCoord0</c>). Member
/// names follow the Direct3D output: the semantic in lower case without SV_, with the index when it is not 0 (<c>vertex</c> for POSITION).
/// </remarks>
/// <param name="Name">The semantic name, such as TEXCOORD or SV_Target.</param>
/// <param name="Index">The semantic index.</param>
internal readonly record struct GlesSemantic(string Name, int Index)
{
	private static readonly string[] Prefixes = ["in_var_", "out_var_", "vs_", "in_", "out_", "ds_", "gs_", "hs_", "xlv_", "xlat_"];

	/// <summary>
	/// The vertex input names hlsl2glsl writes for the semantics that have no numbered form in its output.
	/// </summary>
	private static readonly Dictionary<string, string> Hlsl2GlslAttributes = new(StringComparer.Ordinal)
	{
		["_glesVertex"] = "POSITION",
		["_glesNormal"] = "NORMAL",
		["_glesColor"] = "COLOR",
		["_glesTANGENT"] = "TANGENT",
	};

	/// <summary>
	/// The prefix of hlsl2glsl's texture coordinate inputs, which end in the semantic index.
	/// </summary>
	private const string Hlsl2GlslTexcoordPrefix = "_glesMultiTexCoord";

	private static readonly HashSet<string> HlslKeywords = new(
	[
		"sample", "centroid", "linear", "point", "line", "triangle", "vector", "matrix", "pass", "technique", "texture", "sampler",
		"in", "out", "inout", "uniform", "register", "packoffset", "string", "compile", "half", "double", "dword", "precise", "shared",
	], StringComparer.Ordinal);

	/// <summary>
	/// The semantic as written after the colon, such as TEXCOORD1 or SV_Target0.
	/// </summary>
	public string Text => Index == 0 && Name.ToUpperInvariant() is "POSITION" or "NORMAL" or "TANGENT" or "SV_POSITION" or "PSIZE" or "BINORMAL"
		? Name
		: string.Create(CultureInfo.InvariantCulture, $"{Name}{Index}");

	/// <summary>
	/// The struct member name for this semantic.
	/// </summary>
	public string MemberName
	{
		get
		{
			string upper = Name.ToUpperInvariant();
			string name = upper switch
			{
				"SV_POSITION" => "position",
				"POSITION" => "vertex",
				_ => upper.StartsWith("SV_", StringComparison.Ordinal) ? upper[3..].ToLowerInvariant() : upper.ToLowerInvariant(),
			};
			if (HlslKeywords.Contains(name))
			{
				name += "_";
			}
			return Index > 0 ? string.Create(CultureInfo.InvariantCulture, $"{name}{Index}") : name;
		}
	}

	/// <summary>
	/// Recovers the semantic from an interface variable name, or returns false when the name does not follow Unity's naming.
	/// </summary>
	public static bool TryParse(string glslName, out GlesSemantic semantic)
	{
		semantic = default;
		if (Hlsl2GlslAttributes.TryGetValue(glslName, out string? attribute))
		{
			semantic = new GlesSemantic(attribute, 0);
			return true;
		}
		if (glslName.StartsWith(Hlsl2GlslTexcoordPrefix, StringComparison.Ordinal))
		{
			if (!int.TryParse(glslName.AsSpan(Hlsl2GlslTexcoordPrefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out int texcoord))
			{
				return false;
			}
			semantic = new GlesSemantic("TEXCOORD", texcoord);
			return true;
		}
		string rest = glslName;
		foreach (string prefix in Prefixes)
		{
			if (rest.StartsWith(prefix, StringComparison.Ordinal) && rest.Length > prefix.Length)
			{
				rest = rest[prefix.Length..];
				break;
			}
		}
		int digits = rest.Length;
		while (digits > 0 && char.IsAsciiDigit(rest[digits - 1]))
		{
			digits--;
		}
		string name = rest[..digits];
		if (name.Length == 0 || !name.All(c => char.IsAsciiLetterUpper(c) || c == '_' || (name.StartsWith("SV_", StringComparison.Ordinal) && char.IsAsciiLetter(c))))
		{
			return false;
		}
		int index = 0;
		if (digits < rest.Length && !int.TryParse(rest.AsSpan(digits), NumberStyles.None, CultureInfo.InvariantCulture, out index))
		{
			return false;
		}
		semantic = new GlesSemantic(name, index);
		return true;
	}
}
