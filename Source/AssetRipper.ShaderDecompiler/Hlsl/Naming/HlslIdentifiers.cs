using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace AssetRipper.ShaderDecompiler.Hlsl.Naming;

/// <summary>
/// Rules for the readable names the decompiler invents: valid HLSL identifiers that do not collide with keywords,
/// intrinsic functions or the lower case macros of Unity's shader libraries.
/// </summary>
/// <remarks>
/// The output may later include Unity's shader libraries, whose macros replace every identifier of their name, so a local
/// called like one of them would be rewritten. Locals may hide global variables (HLSL scoping allows it), but a function
/// never reads a global under the name of one of its locals, because the names of the globals it reads are reserved too.
/// </remarks>
internal static partial class HlslIdentifiers
{
	private static readonly HashSet<string> Reserved = new(
	[
		// Keywords and reserved words.
		"AppendStructuredBuffer", "BlendState", "Buffer", "ByteAddressBuffer", "CompileShader", "ComputeShader", "ConsumeStructuredBuffer",
		"DepthStencilState", "DepthStencilView", "DomainShader", "GeometryShader", "Hullshader", "InputPatch", "LineStream", "OutputPatch",
		"PixelShader", "PointStream", "RWBuffer", "RWByteAddressBuffer", "RWStructuredBuffer", "RWTexture1D", "RWTexture2D", "RWTexture3D",
		"RasterizerState", "RenderTargetView", "SamplerComparisonState", "SamplerState", "StructuredBuffer", "Texture1D", "Texture2D",
		"Texture3D", "TextureCube", "TriangleStream", "VertexShader", "asm", "asm_fragment", "auto", "bool", "break", "case", "catch",
		"cbuffer", "centroid", "char", "class", "column_major", "compile", "compile_fragment", "const", "const_cast", "continue",
		"default", "delete", "discard", "do", "double", "dword", "dynamic_cast", "else", "enum", "explicit", "export", "extern", "false",
		"float", "for", "friend", "fxgroup", "globallycoherent", "goto", "groupshared", "half", "if", "in", "inline", "inout", "int",
		"interface", "line", "lineadj", "linear", "long", "matrix", "min10float", "min12int", "min16float", "min16int", "min16uint",
		"mutable", "namespace", "new", "nointerpolation", "noperspective", "operator", "out", "packoffset", "pass", "pixelfragment",
		"point", "precise", "private", "protected", "public", "register", "reinterpret_cast", "return", "row_major", "sample", "sampler",
		"shared", "short", "signed", "sizeof", "snorm", "stateblock", "stateblock_state", "static", "static_cast", "string", "struct",
		"switch", "tbuffer", "technique", "technique10", "technique11", "template", "texture", "this", "throw", "triangle", "triangleadj",
		"true", "try", "typedef", "typename", "uint", "uniform", "union", "unorm", "unsigned", "using", "vector", "vertexfragment",
		"virtual", "void", "volatile", "while",
		// Intrinsic functions.
		"abs", "acos", "all", "any", "asdouble", "asfloat", "asin", "asint", "asuint", "atan", "atan2", "ceil", "clamp", "clip", "cos",
		"cosh", "countbits", "cross", "ddx", "ddy", "degrees", "determinant", "distance", "dot", "dst", "exp", "exp2", "faceforward",
		"firstbithigh", "firstbitlow", "floor", "fma", "fmod", "frac", "frexp", "fwidth", "isfinite", "isinf", "isnan", "ldexp", "length",
		"lerp", "lit", "log", "log10", "log2", "mad", "max", "min", "modf", "msad4", "mul", "noise", "normalize", "pow", "radians", "rcp",
		"reflect", "refract", "reversebits", "round", "rsqrt", "saturate", "sign", "sin", "sincos", "sinh", "smoothstep", "sqrt", "step",
		"tan", "tanh", "transpose", "trunc",
		// Lower case macros and types of Unity's built-in and Scriptable Render Pipeline shader libraries.
		"fixed", "fixed2", "fixed3", "fixed4", "real", "real2", "real3", "real4", "half2", "half3", "half4", "mainTexUV", "vertColor",
		"vertTexcoord", "vertFading", "vertDistortion", "fragCameraFading", "fragColorMode", "fragDistortion", "fragSoftParticles", "jj",
		"jj2", "x", "unityShadowCoord", "unityShadowCoord2", "unityShadowCoord3", "unityShadowCoord4", "customTextureVertexNum",
		"wind_cross", "tex2DArray", "tex2DArraylod", "tex2Dgrad", "tex3Dgrad", "texCUBEgrad", "texRECT", "samplerRECT",
		// Names the HLSL writer gives its own parameters and structs.
		"o", "v", "i", "appdata", "v2f", "v2f_fragment", "fout", "vert", "frag", "geom", "hull", "domain", "patchconstants",
	], StringComparer.Ordinal);

	/// <summary>
	/// Whether <paramref name="name"/> may not be used for an invented local or member.
	/// </summary>
	public static bool IsReserved(string name)
	{
		return Reserved.Contains(name) || IsScratchName(name) || name.StartsWith("unity_", StringComparison.Ordinal)
			|| name.StartsWith("UNITY_", StringComparison.Ordinal) || name.StartsWith("SV_", StringComparison.OrdinalIgnoreCase)
			|| IsTypeName(name) || Libraries.ShaderLibraryCatalog.Defines(name);
	}

	/// <summary>
	/// Returns <paramref name="name"/>, or the name with a number added when it is already in <paramref name="used"/>, and
	/// adds the result to <paramref name="used"/>. A reserved name gets an underscore first.
	/// </summary>
	public static string MakeUnique(string name, HashSet<string> used)
	{
		string stem = IsReserved(name) ? name + "_" : name;
		string result = stem;
		for (int i = 2; !used.Add(result); i++)
		{
			// A digit right after some names makes another reserved name (tmp2, float2), so those get a separator.
			result = string.Create(CultureInfo.InvariantCulture, $"{stem}{i}");
			if (IsReserved(result))
			{
				result = string.Create(CultureInfo.InvariantCulture, $"{stem}_{i}");
			}
		}
		return result;
	}

	/// <summary>
	/// Turns a shader property or texture name into a camel case identifier: <c>_MainTex</c> becomes <c>mainTex</c>,
	/// <c>unity_SpecCube0</c> becomes <c>specCube0</c>.
	/// </summary>
	/// <returns>The identifier, or an empty string when nothing usable is left.</returns>
	public static string ToCamelCase(string name)
	{
		string trimmed = name;
		if (trimmed.StartsWith("unity_", StringComparison.Ordinal))
		{
			trimmed = trimmed["unity_".Length..];
		}
		StringBuilder builder = new(trimmed.Length);
		bool upperNext = false;
		foreach (char c in trimmed)
		{
			if (char.IsAsciiLetterOrDigit(c))
			{
				if (builder.Length == 0)
				{
					if (char.IsAsciiDigit(c))
					{
						continue;
					}
					builder.Append(char.ToLowerInvariant(c));
				}
				else
				{
					builder.Append(upperNext ? char.ToUpperInvariant(c) : c);
				}
				upperNext = false;
			}
			else
			{
				upperNext = builder.Length > 0;
			}
		}
		// A name in capitals, such as _MASK, reads better entirely in lower case.
		string result = builder.ToString();
		if (result.Length > 1 && result.Skip(1).All(c => !char.IsAsciiLetterLower(c)))
		{
			return result.ToLowerInvariant();
		}
		// A leading abbreviation is lower case too, up to the capital that starts the next word: _GUIClipTexture becomes
		// guiClipTexture.
		int capitals = 1;
		while (capitals < result.Length && char.IsAsciiLetterUpper(result[capitals]))
		{
			capitals++;
		}
		if (capitals > 1 && capitals < result.Length && char.IsAsciiLetterLower(result[capitals]))
		{
			result = string.Concat(result[..(capitals - 1)].ToLowerInvariant(), result.AsSpan(capitals - 1));
		}
		return result;
	}

	/// <summary>
	/// Whether a name is a scratch variable the HLSL writer declares itself, such as <c>split0</c> or <c>resinfo3</c>.
	/// </summary>
	private static bool IsScratchName(string name)
	{
		ReadOnlySpan<string> prefixes = ["split", "resinfo", "sampleinfo", "bufinfo", "atomic", "words", "append", "consume", "icb", "xtmp", "in", "out", "tmp", "itmp"];
		foreach (string prefix in prefixes)
		{
			if (name.Length > prefix.Length && name.StartsWith(prefix, StringComparison.Ordinal) && char.IsAsciiDigit(name[prefix.Length]))
			{
				return true;
			}
		}
		return false;
	}

	/// <summary>
	/// Whether a name is a vector or matrix type, such as <c>float3</c> or <c>uint2x4</c>.
	/// </summary>
	private static bool IsTypeName(string name)
	{
		return TypeName().IsMatch(name);
	}

	[GeneratedRegex(@"^(?:float|int|uint|bool|half|double|min16float|min16int|min16uint|min10float|min12int|dword|fixed|real)[1-4](?:x[1-4])?$")]
	private static partial Regex TypeName();
}
