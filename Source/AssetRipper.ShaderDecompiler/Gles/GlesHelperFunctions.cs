using System.Globalization;

namespace AssetRipper.ShaderDecompiler.Gles;

/// <summary>
/// HLSL helper functions for GLSL built-ins that HLSL lacks or defines differently.
/// </summary>
/// <remarks>
/// Each helper is written once per program and type, before the functions that call it. The names start with <c>glsl_</c>, which
/// Unity's GLSL never uses.
/// </remarks>
internal static class GlesHelperFunctions
{
	/// <summary>
	/// The name of the GLSL mod helper.
	/// </summary>
	public const string ModName = "glsl_mod";

	/// <summary>
	/// The name of the bitfieldExtract helper.
	/// </summary>
	public const string BitfieldExtractName = "glsl_bitfieldExtract";

	/// <summary>
	/// The name of the bitfieldInsert helper.
	/// </summary>
	public const string BitfieldInsertName = "glsl_bitfieldInsert";

	/// <summary>
	/// The name of the packHalf2x16 helper.
	/// </summary>
	public const string PackHalf2x16Name = "glsl_packHalf2x16";

	/// <summary>
	/// The name of the unpackHalf2x16 helper.
	/// </summary>
	public const string UnpackHalf2x16Name = "glsl_unpackHalf2x16";

	/// <summary>
	/// The name of the packUnorm4x8 helper.
	/// </summary>
	public const string PackUnorm4x8Name = "glsl_packUnorm4x8";

	/// <summary>
	/// The name of the unpackUnorm4x8 helper.
	/// </summary>
	public const string UnpackUnorm4x8Name = "glsl_unpackUnorm4x8";

	/// <summary>
	/// The name of the textureSize helpers.
	/// </summary>
	public const string TextureSizeName = "glsl_textureSize";

	/// <summary>
	/// The name of the normal map helper.
	/// </summary>
	public const string NormalMapName = "glsl_normalMapAsRgb";

	/// <summary>
	/// Returns a normal map sample in the RGB form OpenGL ES programs read.
	/// </summary>
	/// <remarks>
	/// Unity compiles OpenGL ES programs with UNITY_NO_DXT5nm, so they read normal maps as RGB. On Direct3D, Unity stores normal maps
	/// with two channels (DXT5nm with x in alpha, or BC5 with x in red and alpha 1), which Direct3D programs unpack by multiplying red
	/// by alpha. The helper does the same and rebuilds z, so the translated code gets the normal it expects with every encoding.
	/// </remarks>
	public const string NormalMap = """
		float4 glsl_normalMapAsRgb(float4 packed)
		{
			packed.x *= packed.w;
			float2 xy = packed.xy * 2.0 - 1.0;
			return float4(packed.xy, sqrt(saturate(1.0 - dot(xy, xy))) * 0.5 + 0.5, 1.0);
		}
		""";

	/// <summary>
	/// packHalf2x16.
	/// </summary>
	public const string PackHalf2x16 = """
		uint glsl_packHalf2x16(float2 v)
		{
			return f32tof16(v.x) | (f32tof16(v.y) << 16);
		}
		""";

	/// <summary>
	/// unpackHalf2x16.
	/// </summary>
	public const string UnpackHalf2x16 = """
		float2 glsl_unpackHalf2x16(uint v)
		{
			return float2(f16tof32(v), f16tof32(v >> 16));
		}
		""";

	/// <summary>
	/// packUnorm4x8.
	/// </summary>
	public const string PackUnorm4x8 = """
		uint glsl_packUnorm4x8(float4 v)
		{
			uint4 u = (uint4)round(saturate(v) * 255.0);
			return u.x | (u.y << 8) | (u.z << 16) | (u.w << 24);
		}
		""";

	/// <summary>
	/// unpackUnorm4x8.
	/// </summary>
	public const string UnpackUnorm4x8 = """
		float4 glsl_unpackUnorm4x8(uint p)
		{
			return float4(p & 0xFFu, (p >> 8) & 0xFFu, (p >> 16) & 0xFFu, p >> 24) / 255.0;
		}
		""";

	/// <summary>
	/// GLSL mod for one float type: x - y * floor(x / y).
	/// </summary>
	public static string Mod(string type) => $$"""
		{{type}} glsl_mod({{type}} x, {{type}} y)
		{
			return x - y * floor(x / y);
		}
		""";

	/// <summary>
	/// bitfieldExtract for one int or uint type. Signed values are sign-extended from the top extracted bit, as in GLSL.
	/// </summary>
	public static string BitfieldExtract(GlslType type)
	{
		string name = type.ToHlsl();
		if (type.Base == GlslBaseType.Int)
		{
			return $$"""
				{{name}} glsl_bitfieldExtract({{name}} value, int offset, int bits)
				{
					return bits == 0 ? ({{name}})0 : (value << (32 - offset - bits)) >> (32 - bits);
				}
				""";
		}
		return $$"""
			{{name}} glsl_bitfieldExtract({{name}} value, int offset, int bits)
			{
				uint mask = bits >= 32 ? 0xFFFFFFFFu : (1u << (uint)bits) - 1u;
				return bits == 0 ? ({{name}})0 : (value >> (uint)offset) & mask;
			}
			""";
	}

	/// <summary>
	/// bitfieldInsert for one int or uint type.
	/// </summary>
	public static string BitfieldInsert(GlslType type)
	{
		string name = type.ToHlsl();
		string unsigned = type.WithBase(GlslBaseType.UInt).ToHlsl();
		return $$"""
			{{name}} glsl_bitfieldInsert({{name}} base, {{name}} insert, int offset, int bits)
			{
				uint mask = (bits >= 32 ? 0xFFFFFFFFu : (1u << (uint)bits) - 1u) << (uint)offset;
				return ({{name}})((({{unsigned}})base & ~mask) | ((({{unsigned}})insert << (uint)offset) & mask));
			}
			""";
	}

	/// <summary>
	/// textureSize for one texture type.
	/// </summary>
	/// <param name="info">The sampler description.</param>
	public static string TextureSize(GlslSamplerInfo info)
	{
		string type = info.HlslType;
		string result = info.SizeComponents == 1 ? "int" : string.Create(CultureInfo.InvariantCulture, $"int{info.SizeComponents}");
		(string outputs, string value) = info.HlslTexture switch
		{
			"Texture1D" => ("width, levels", "width"),
			"Texture1DArray" => ("width, elements, levels", "width, elements"),
			"Texture2D" or "TextureCube" => ("width, height, levels", "width, height"),
			"Texture2DArray" or "TextureCubeArray" => ("width, height, elements, levels", "width, height, elements"),
			"Texture3D" => ("width, height, depth, levels", "width, height, depth"),
			"Texture2DMS" => ("width, height, samples", "width, height"),
			"Texture2DMSArray" => ("width, height, elements, samples", "width, height, elements"),
			_ => ("width", "width"),
		};
		bool hasLevels = !info.IsMultisampled && !info.IsBuffer;
		string parameters = hasLevels ? $"{type} t, int lod" : $"{type} t";
		string call = hasLevels ? $"t.GetDimensions((uint)lod, {outputs});" : $"t.GetDimensions({outputs});";
		return $$"""
			{{result}} glsl_textureSize({{parameters}})
			{
				uint {{outputs}};
				{{call}}
				return {{result}}({{value}});
			}
			""";
	}
}
