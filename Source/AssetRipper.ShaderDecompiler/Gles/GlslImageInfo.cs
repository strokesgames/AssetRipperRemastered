using System.Globalization;

namespace AssetRipper.ShaderDecompiler.Gles;

/// <summary>
/// What a GLSL image type becomes in HLSL: an unordered access view (RWTexture2D and so on).
/// </summary>
/// <remarks>
/// HLSLcc and SPIRV-Cross write an HLSL RWTexture as a GLSL image with the texel format as a layout qualifier (<c>rgba32f</c>,
/// <c>r32ui</c>). The format decides the number of components of the HLSL element type; GLSL reads always return four components.
/// Direct3D has no cube map UAVs: cube and cube array images are 2D arrays, addressed by face (and face plus six times the cube index),
/// the same coordinates GLSL uses.
/// </remarks>
/// <param name="HlslTexture">The HLSL resource type without its element type, such as RWTexture2D.</param>
/// <param name="ResultBase">The component type: float, int or uint.</param>
/// <param name="CoordinateSize">The number of components of an image coordinate.</param>
/// <param name="SizeComponents">The number of components imageSize returns.</param>
/// <param name="IsCube">Whether the image is a cube or cube array image, stored as a 2D array.</param>
/// <param name="Components">The number of components of the texel format, 4 when the declaration names no format.</param>
internal sealed record class GlslImageInfo(string HlslTexture, GlslBaseType ResultBase, int CoordinateSize, int SizeComponents, bool IsCube, int Components)
{
	/// <summary>
	/// The HLSL element type, such as <c>float4</c> or <c>uint</c>.
	/// </summary>
	public string ElementType
	{
		get
		{
			string component = ResultBase switch
			{
				GlslBaseType.Int => "int",
				GlslBaseType.UInt => "uint",
				_ => "float",
			};
			return Components > 1 ? string.Create(CultureInfo.InvariantCulture, $"{component}{Components}") : component;
		}
	}

	/// <summary>
	/// The full HLSL resource type, such as <c>RWTexture2D&lt;float4&gt;</c>.
	/// </summary>
	public string HlslType => $"{HlslTexture}<{ElementType}>";

	/// <summary>
	/// Looks up a GLSL image type name.
	/// </summary>
	/// <param name="name">The GLSL type name, such as image2D or uimage3D.</param>
	/// <param name="info">The image description, with four components until the declaration's format is known.</param>
	/// <returns>True when <paramref name="name"/> is an image type Direct3D 11 can express.</returns>
	public static bool TryGet(string name, [NotNullWhen(true)] out GlslImageInfo? info)
	{
		GlslBaseType result = GlslBaseType.Float;
		string rest = name;
		if (rest.StartsWith("iimage", StringComparison.Ordinal))
		{
			result = GlslBaseType.Int;
			rest = rest[1..];
		}
		else if (rest.StartsWith("uimage", StringComparison.Ordinal))
		{
			result = GlslBaseType.UInt;
			rest = rest[1..];
		}
		info = rest switch
		{
			"image1D" => new("RWTexture1D", result, 1, 1, false, 4),
			"image1DArray" => new("RWTexture1DArray", result, 2, 2, false, 4),
			"image2D" => new("RWTexture2D", result, 2, 2, false, 4),
			"image2DArray" => new("RWTexture2DArray", result, 3, 3, false, 4),
			"image3D" => new("RWTexture3D", result, 3, 3, false, 4),
			"imageCube" => new("RWTexture2DArray", result, 3, 2, true, 4),
			"imageCubeArray" => new("RWTexture2DArray", result, 3, 3, true, 4),
			"imageBuffer" => new("RWBuffer", result, 1, 1, false, 4),
			_ => null,
		};
		return info is not null;
	}

	/// <summary>
	/// The number of components of a GLSL image format layout qualifier, such as 4 for <c>rgba8</c> and 1 for <c>r32ui</c>, or 0 when
	/// <paramref name="format"/> is not a format.
	/// </summary>
	public static int GetFormatComponents(string format)
	{
		if (format.StartsWith("rgba", StringComparison.Ordinal) || format.StartsWith("rgb10_a2", StringComparison.Ordinal))
		{
			return 4;
		}
		if (format.StartsWith("r11f_g11f_b10f", StringComparison.Ordinal))
		{
			return 3;
		}
		if (format.StartsWith("rg", StringComparison.Ordinal) && format.Length > 2 && char.IsAsciiDigit(format[2]))
		{
			return 2;
		}
		if (format.StartsWith('r') && format.Length > 1 && char.IsAsciiDigit(format[1]))
		{
			return 1;
		}
		return 0;
	}
}
