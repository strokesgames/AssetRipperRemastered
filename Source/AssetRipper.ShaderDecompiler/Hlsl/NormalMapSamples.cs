using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader.SerializedShader;
using AssetRipper.SourceGenerated.Subclasses.SerializedShader;

namespace AssetRipper.ShaderDecompiler.Hlsl;

/// <summary>
/// HLSL helpers that turn a normal map sample, as Direct3D stores normal maps, into the form a translated program reads.
/// </summary>
/// <remarks>
/// <para>
/// In a Direct3D project, Unity stores normal maps with two channels: DXT5nm (1, y, 1, x) or BC5 (x, y, 0, 1). Either way red times
/// alpha is x and green is y, which is how Unity's code for desktop platforms reads them (UnpackNormalmapRGorAG).
/// </para>
/// <para>
/// Programs compiled for mobile platforms read them in one of two other ways. With the default XYZ encoding Unity defines
/// UNITY_NO_DXT5nm and the code reads x, y and z from red, green and blue. With the DXT5nm-style encoding it defines
/// UNITY_ASTC_NORMALMAP_ENCODING and the code takes x from alpha alone (UnpackNormalAG, UnpackNormalDXT5nm). No single value serves
/// every reader: red has to be x for the RGB form and alpha has to be x for the alpha form, but then red times alpha is no longer x.
/// So programs from mobile build targets get <see cref="Mobile"/>, which serves the two mobile readers, and other programs get
/// <see cref="Rgb"/>, which serves the RGB form and the red-times-alpha reader.
/// </para>
/// </remarks>
internal static class NormalMapSamples
{
	/// <summary>
	/// The name of <see cref="Rgb"/>.
	/// </summary>
	public const string RgbName = "glsl_normalMapAsRgb";

	/// <summary>
	/// Returns the normal in red, green and blue and 1 in alpha, for programs that read the RGB form or multiply red by alpha.
	/// </summary>
	public const string Rgb = """
		float4 glsl_normalMapAsRgb(float4 packed)
		{
			packed.x *= packed.w;
			float2 xy = packed.xy * 2.0 - 1.0;
			return float4(packed.xy, sqrt(saturate(1.0 - dot(xy, xy))) * 0.5 + 0.5, 1.0);
		}
		""";

	/// <summary>
	/// The name of <see cref="Mobile"/>.
	/// </summary>
	public const string MobileName = "hlsl_normalMapForMobile";

	/// <summary>
	/// Returns the normal in red, green and blue and x again in alpha, for mobile programs, which read the RGB form or take x from alpha.
	/// </summary>
	public const string Mobile = """
		float4 hlsl_normalMapForMobile(float4 packed)
		{
			packed.x *= packed.w;
			float2 xy = packed.xy * 2.0 - 1.0;
			return float4(packed.xy, sqrt(saturate(1.0 - dot(xy, xy))) * 0.5 + 0.5, packed.x);
		}
		""";

	/// <summary>
	/// Whether programs built for <paramref name="buildTarget"/> read normal maps the way mobile platforms store them.
	/// </summary>
	/// <remarks>
	/// Android (and Magic Leap, which runs Android), iOS, tvOS and visionOS store normal maps as RGB or ASTC. Desktop platforms
	/// store them as Direct3D does; WebGL counts with them, since this code does not know its encoding.
	/// </remarks>
	public static bool IsMobile(BuildTarget buildTarget)
	{
		return buildTarget is BuildTarget.Android or BuildTarget.Lumin or BuildTarget.iOS or BuildTarget.tvOS or BuildTarget.VisionOS;
	}

	/// <summary>
	/// The texture properties of <paramref name="shader"/> marked as normal maps ([Normal]).
	/// </summary>
	public static List<string> GetTextures(ISerializedShader shader)
	{
		return shader.PropInfo.Props
			.Where(p => p.GetType_() == SerializedPropertyType.Texture && (p.GetFlags() & SerializedPropertyFlag.Normal) != 0)
			.Select(p => p.Name.String)
			.ToList();
	}
}
