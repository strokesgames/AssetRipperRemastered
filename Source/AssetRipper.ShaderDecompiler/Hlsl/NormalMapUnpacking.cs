using AssetRipper.ShaderDecompiler.Usil;
using System.Text;

namespace AssetRipper.ShaderDecompiler.Hlsl;

/// <summary>
/// The helper function that gives a program compiled to read normal maps as RGB the normal it expects from every normal map
/// encoding.
/// </summary>
/// <remarks>
/// <para>
/// Unity compiles the programs of mobile builds with UNITY_NO_DXT5nm, so they read the RGB of a normal map. On a desktop
/// platform the editor stores normal maps with two channels instead (DXT5nm with x in alpha, or BC5 with x in red and
/// alpha 1), where such a program would read a wrong normal. Samples marked with
/// <see cref="UsilInstruction.ConvertsNormalMapToRgb"/> go through the helper, which unpacks x and y the way Unity's
/// Direct3D code does (red times alpha, then green) and rebuilds z.
/// </para>
/// <para>
/// The helper returns alpha 1, so code that unpacks the two-channel form itself gets the same normal, and an RGB normal map
/// keeps its x and y. The GLES translator has the same helper, see <see cref="Gles.GlesHelperFunctions.NormalMap"/>.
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
			return float4(packed.xy, sqrt(saturate(1.0 - dot(xy, xy))) * 0.5 + 0.5, 1.0);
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
