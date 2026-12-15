using AssetRipper.ShaderDecompiler.Usil;

namespace AssetRipper.ShaderDecompiler.ShaderLab;

/// <summary>
/// The pragmas of a pass whose programs use Shader Model 6 functions, such as wave operations, that FXC cannot compile.
/// </summary>
/// <remarks>
/// Such a pass is compiled with DXC (<c>#pragma use_dxc</c>), as the original was, and declares the features it needs
/// with <c>#pragma require</c>, so Unity only runs it where the hardware has them. OpenGL cannot express wave operations
/// or 64-bit integers, so the pass excludes the OpenGL renderers, as such a shader has to. Passes without such functions
/// keep being written for FXC and Shader Model 5, which also runs on Direct3D 11.
/// </remarks>
internal static class ShaderModel6Pragmas
{
	/// <summary>
	/// The pragma lines for the programs of a pass, empty when none of them needs Shader Model 6.
	/// </summary>
	public static List<string> Build(IEnumerable<UShaderProgram?> programs)
	{
		SortedSet<string> features = new(StringComparer.Ordinal);
		foreach (UShaderProgram? program in programs)
		{
			if (program is not null)
			{
				features.UnionWith(program.RequiredFeatures);
			}
		}
		return BuildForFeatures(features);
	}

	/// <summary>
	/// The pragma lines for a pass that needs <paramref name="features"/>, written in the given order; empty when there are none.
	/// </summary>
	/// <remarks>
	/// The text converters (Metal) know the features without USIL programs.
	/// </remarks>
	public static List<string> BuildForFeatures(IReadOnlyCollection<string> features)
	{
		if (features.Count == 0)
		{
			return [];
		}
		return ["#pragma use_dxc", $"#pragma require {string.Join(' ', features)}", "#pragma exclude_renderers gles3 glcore"];
	}
}
