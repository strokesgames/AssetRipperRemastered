using System.Text.RegularExpressions;

namespace AssetRipper.ShaderDecompiler.Validation;

/// <summary>
/// Finds the sampler declarations in HLSL source that Unity's shader compiler would reject.
/// </summary>
/// <remarks>
/// <para>
/// Unity binds a separate sampler by its name. <c>sampler</c> followed by the name of a texture the shader declares takes
/// that texture's sampler state, and a name that contains a filter mode (point, linear or trilinear) and a wrap mode
/// (clamp, repeat, mirror or mirroronce), in any case, is an inline sampler state. Unity fails the import of any other
/// name with "Unrecognized sampler", which D3DCompile does not check, so decompiled output can compile and still be
/// rejected.
/// </para>
/// <para>
/// The declarations of all variants in the source are checked together, so a sampler named after a texture that only
/// another variant declares is not reported.
/// </para>
/// </remarks>
public static partial class UnitySamplerNameValidator
{
	private static readonly string[] FilterWords = ["point", "linear"];

	private static readonly string[] WrapWords = ["clamp", "repeat", "mirror"];

	/// <summary>
	/// The distinct names of the declared samplers that Unity would reject, in declaration order.
	/// </summary>
	/// <param name="hlsl">The HLSL source of a program block.</param>
	public static List<string> FindRejectedSamplers(string hlsl)
	{
		string code = LineComment().Replace(hlsl, string.Empty);
		HashSet<string> textures = new(StringComparer.Ordinal);
		foreach (Match match in TextureDeclaration().Matches(code))
		{
			textures.Add(match.Groups[1].Value);
		}
		List<string> rejected = [];
		foreach (Match match in SamplerDeclaration().Matches(code))
		{
			string name = match.Groups[1].Value;
			if (!IsAccepted(name, textures) && !rejected.Contains(name, StringComparer.Ordinal))
			{
				rejected.Add(name);
			}
		}
		return rejected;
	}

	/// <summary>
	/// Whether Unity accepts a sampler named <paramref name="name"/> in a shader that declares <paramref name="textures"/>.
	/// </summary>
	public static bool IsAccepted(string name, IReadOnlySet<string> textures)
	{
		return IsInlineSamplerName(name)
			|| (name.StartsWith("sampler", StringComparison.Ordinal) && textures.Contains(name["sampler".Length..]));
	}

	/// <summary>
	/// Whether Unity reads <paramref name="name"/> as an inline sampler state.
	/// </summary>
	/// <remarks>
	/// Trilinear contains linear and mirroronce contains mirror, so the shorter words cover them.
	/// </remarks>
	public static bool IsInlineSamplerName(string name)
	{
		return FilterWords.Any(w => name.Contains(w, StringComparison.OrdinalIgnoreCase))
			&& WrapWords.Any(w => name.Contains(w, StringComparison.OrdinalIgnoreCase));
	}

	[GeneratedRegex(@"//[^\n]*")]
	private static partial Regex LineComment();

	[GeneratedRegex(@"\b(?:SamplerState|SamplerComparisonState)\s+(\w+)")]
	private static partial Regex SamplerDeclaration();

	[GeneratedRegex(@"\bTexture(?:1D|2D|3D|Cube)(?:Array|MSArray|MS)?\s*(?:<[^>;]*>)?\s+(\w+)")]
	private static partial Regex TextureDeclaration();
}
