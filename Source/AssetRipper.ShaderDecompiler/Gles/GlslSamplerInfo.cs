namespace AssetRipper.ShaderDecompiler.Gles;

/// <summary>
/// What a GLSL sampler type becomes in HLSL and how its texture functions translate.
/// </summary>
/// <param name="HlslTexture">The HLSL texture type without its element type, such as Texture2DArray.</param>
/// <param name="ResultBase">The component type the texture returns: float, int or uint.</param>
/// <param name="CoordinateSize">The number of components of a sampling coordinate, without the depth reference.</param>
/// <param name="LoadSize">The number of components of an integer texel coordinate (texelFetch), without the mip level.</param>
/// <param name="SizeComponents">The number of components textureSize returns.</param>
/// <param name="IsShadow">Whether the sampler compares against a depth reference.</param>
/// <param name="IsMultisampled">Whether the texture is multisampled: texelFetch takes a sample index instead of a mip level.</param>
/// <param name="IsBuffer">Whether the texture is a texel buffer, which has no mip levels.</param>
internal sealed record class GlslSamplerInfo(string HlslTexture, GlslBaseType ResultBase, int CoordinateSize, int LoadSize, int SizeComponents, bool IsShadow, bool IsMultisampled, bool IsBuffer)
{
	/// <summary>
	/// The full HLSL texture type, such as <c>Texture2D&lt;float4&gt;</c>.
	/// </summary>
	public string HlslType => ResultBase switch
	{
		GlslBaseType.Int => $"{HlslTexture}<int4>",
		GlslBaseType.UInt => $"{HlslTexture}<uint4>",
		_ => $"{HlslTexture}<float4>",
	};

	/// <summary>
	/// Whether the texture is a cube map (TextureCube or TextureCubeArray), which has no texel loads or offsets.
	/// </summary>
	public bool IsCube => HlslTexture.StartsWith("TextureCube", StringComparison.Ordinal);

	/// <summary>
	/// Looks up a GLSL sampler type name.
	/// </summary>
	/// <param name="name">The GLSL type name, such as sampler2DShadow or usampler3D.</param>
	/// <param name="info">The sampler description.</param>
	/// <returns>True when <paramref name="name"/> is a sampler type HLSL can express.</returns>
	public static bool TryGet(string name, [NotNullWhen(true)] out GlslSamplerInfo? info)
	{
		GlslBaseType result = GlslBaseType.Float;
		string rest = name;
		if (rest.StartsWith("isampler", StringComparison.Ordinal))
		{
			result = GlslBaseType.Int;
			rest = rest[1..];
		}
		else if (rest.StartsWith("usampler", StringComparison.Ordinal))
		{
			result = GlslBaseType.UInt;
			rest = rest[1..];
		}
		bool floatOnly = result == GlslBaseType.Float;
		info = rest switch
		{
			"sampler1D" => new("Texture1D", result, 1, 1, 1, false, false, false),
			"sampler1DArray" => new("Texture1DArray", result, 2, 2, 2, false, false, false),
			"sampler2D" => new("Texture2D", result, 2, 2, 2, false, false, false),
			"sampler2DArray" => new("Texture2DArray", result, 3, 3, 3, false, false, false),
			"sampler3D" => new("Texture3D", result, 3, 3, 3, false, false, false),
			"samplerCube" => new("TextureCube", result, 3, 0, 2, false, false, false),
			"samplerCubeArray" => new("TextureCubeArray", result, 4, 0, 3, false, false, false),
			"sampler2DMS" => new("Texture2DMS", result, 2, 2, 2, false, true, false),
			"sampler2DMSArray" => new("Texture2DMSArray", result, 3, 3, 3, false, true, false),
			"samplerBuffer" => new("Buffer", result, 1, 1, 1, false, false, true),
			"sampler2DShadow" when floatOnly => new("Texture2D", result, 2, 2, 2, true, false, false),
			"sampler2DArrayShadow" when floatOnly => new("Texture2DArray", result, 3, 3, 3, true, false, false),
			"samplerCubeShadow" when floatOnly => new("TextureCube", result, 3, 0, 2, true, false, false),
			"samplerCubeArrayShadow" when floatOnly => new("TextureCubeArray", result, 4, 0, 3, true, false, false),
			"sampler1DShadow" when floatOnly => new("Texture1D", result, 1, 1, 1, true, false, false),
			// An external OES texture (video decoding on Android) is sampled like a 2D texture; the conversion to RGB happens in the
			// sampler, and on Direct3D the same texture is a regular RGB Texture2D.
			"samplerExternalOES" when floatOnly => new("Texture2D", result, 2, 2, 2, false, false, false),
			_ => null,
		};
		return info is not null;
	}
}
