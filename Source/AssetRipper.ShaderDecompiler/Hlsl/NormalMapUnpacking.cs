using AssetRipper.ShaderDecompiler.Usil;
using System.Text;

namespace AssetRipper.ShaderDecompiler.Hlsl;

/// <summary>
/// The helper function that gives a program compiled for a mobile normal map encoding the normal it expects from every
/// encoding an editor on a desktop platform stores.
/// </summary>
/// <remarks>
/// <para>
/// Unity compiles the programs of Android builds with UNITY_NO_DXT5nm, so they read x, y and z from the RGB of a normal map,
/// or, when the Normal Map Encoding player setting is DXT5nm-style, with UNITY_ASTC_NORMALMAP_ENCODING, so they read x from
/// alpha and y from green. On a desktop platform the editor stores normal maps as DXT5nm (x in alpha, red 1) or BC5 (x in
/// red, alpha 1) instead, where such a program would read a wrong normal. Samples marked with
/// <see cref="UsilInstruction.ConvertsNormalMapToRgb"/> go through the helper, which unpacks x and y the way Unity's
/// Direct3D code does (red times alpha, then green) and rebuilds z.
/// </para>
/// <para>
/// The helper returns x in red and in alpha, y in green and z in blue, so both kinds of program read the same normal, and
/// an RGB normal map keeps its x and y. It does not suit code that multiplies red by alpha itself, which only programs
/// for desktop encodings contain. The GLES translator has a similar helper, see
/// <see cref="Gles.GlesHelperFunctions.NormalMap"/>.
/// </para>
/// </remarks>
internal static class NormalMapUnpacking
{
	/// <summary>
	/// The name of the helper function.
	/// </summary>
	public const string FunctionName = "decompiled_normalMapAsRgb";

	/// <summary>
	/// The helper function.
	/// </summary>
	public const string Function = """
		float4 decompiled_normalMapAsRgb(float4 packed)
		{
			packed.x *= packed.w;
			float2 xy = packed.xy * 2.0 - 1.0;
			return float4(packed.xy, sqrt(saturate(1.0 - dot(xy, xy))) * 0.5 + 0.5, packed.x);
		}
		""";

	/// <summary>
	/// Whether <paramref name="program"/> samples a normal map through the helper.
	/// </summary>
	public static bool IsUsedBy(UShaderProgram? program)
	{
		return program is not null && program.Instructions.Any(i => i.ConvertsNormalMapToRgb);
	}

	/// <summary>
	/// Appends the helper function, indented by <paramref name="indent"/> tabs.
	/// </summary>
	public static void Write(StringBuilder builder, int indent)
	{
		string tabs = new('\t', indent);
		foreach (string line in Function.Split('\n'))
		{
			builder.Append(tabs).Append(line).Append('\n');
		}
	}
}
