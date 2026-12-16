using AssetRipper.ShaderDecompiler.Usil;

namespace AssetRipper.ShaderDecompiler.Hlsl.Naming;

/// <summary>
/// Recognizes common values of Unity shaders from what they are computed from (see <see cref="HlslValueTags"/>) and names
/// them the way Unity's own shader code does: <c>positionWS</c>, <c>normalWS</c>, <c>viewDirWS</c>, <c>shadowCoord</c>.
/// </summary>
/// <remarks>
/// A rule matches only when the value depends on nothing but the inputs and parameters that compute that quantity, so a
/// value that mixes a world position with anything else keeps a neutral name instead of a wrong one.
/// </remarks>
internal static class HlslNameRules
{
	/// <summary>
	/// The tag of the vertex position input.
	/// </summary>
	public const string PositionOS = "positionOS";

	/// <summary>
	/// The tag of the vertex normal input.
	/// </summary>
	public const string NormalOS = "normalOS";

	/// <summary>
	/// The tag of the vertex tangent input.
	/// </summary>
	public const string TangentOS = "tangentOS";

	private static readonly string[] ObjectToWorld = ["unity_ObjectToWorld", "UNITY_MATRIX_M", "unity_MatrixM"];
	private static readonly string[] WorldToObject = ["unity_WorldToObject", "UNITY_MATRIX_I_M", "unity_MatrixIM"];
	private static readonly string[] ViewProjection = ["unity_MatrixVP", "unity_StereoMatrixVP", "glstate_matrix_mvp", "unity_MatrixMVP", "UNITY_MATRIX_VP"];
	private static readonly string[] View = ["unity_MatrixV", "unity_StereoMatrixV", "unity_WorldToCamera", "UNITY_MATRIX_V"];
	private static readonly string[] InverseView = ["unity_MatrixInvV", "unity_CameraToWorld", "UNITY_MATRIX_I_V"];
	private static readonly string[] Projection = ["glstate_matrix_projection", "unity_StereoMatrixP", "unity_CameraProjection", "unity_MatrixP", "UNITY_MATRIX_P"];
	private static readonly string[] Positions = [PositionOS, "positionWS", "positionCS"];
	private static readonly string[] SphericalHarmonics = ["unity_SHAr", "unity_SHAg", "unity_SHAb", "unity_SHBr", "unity_SHBg", "unity_SHBb", "unity_SHC"];
	private static readonly string[] CascadeParameters = ["_CascadeShadowSplitSpheres0", "_CascadeShadowSplitSpheres1", "_CascadeShadowSplitSpheres2", "_CascadeShadowSplitSpheres3", "_CascadeShadowSplitSphereRadii"];

	/// <summary>
	/// The names of textures that hold the base color of a material.
	/// </summary>
	private static readonly string[] BaseColorTextures = ["_MainTex", "_BaseMap", "_BaseColorMap"];

	/// <summary>
	/// The name of a value computed from exactly <paramref name="tags"/>, or null when no rule matches.
	/// </summary>
	public static string? Classify(IReadOnlySet<string> tags)
	{
		if (tags.Count == 0)
		{
			return null;
		}
		bool position = tags.Contains(PositionOS) || tags.Contains("positionWS");
		if (tags.Contains("unity_FogParams") && Only(tags, ["unity_FogParams", "_ProjectionParams", "fogFactor", .. Positions, .. ObjectToWorld, .. ViewProjection, .. View, .. Projection]))
		{
			return "fogFactor";
		}
		if (tags.Contains("_MainLightWorldToShadow") && Only(tags, ["_MainLightWorldToShadow", .. CascadeParameters, PositionOS, "positionWS", .. ObjectToWorld]))
		{
			return "shadowCoord";
		}
		if (tags.Contains("_ProjectionParams") && (position || tags.Contains("positionCS"))
			&& Only(tags, ["_ProjectionParams", .. Positions, .. ObjectToWorld, .. ViewProjection, .. View, .. Projection]))
		{
			return "screenPos";
		}
		if (tags.Contains("_WorldSpaceCameraPos") && position
			&& Only(tags, ["_WorldSpaceCameraPos", "unity_OrthoParams", PositionOS, "positionWS", .. ObjectToWorld, .. View]))
		{
			return "viewDirWS";
		}
		if (tags.Contains("_AdditionalLightsPosition") && position && Only(tags, ["_AdditionalLightsPosition", PositionOS, "positionWS", .. ObjectToWorld]))
		{
			return "lightVectorWS";
		}
		if (tags.Contains("_WorldSpaceLightPos0") && position && Only(tags, ["_WorldSpaceLightPos0", PositionOS, "positionWS", .. ObjectToWorld]))
		{
			return "lightVectorWS";
		}
		if (position && (ContainsAny(tags, ViewProjection) || (ContainsAny(tags, View) && ContainsAny(tags, Projection)))
			&& Only(tags, [PositionOS, "positionWS", .. ObjectToWorld, .. ViewProjection, .. View, .. Projection]))
		{
			return "positionCS";
		}
		if (position && ContainsAny(tags, View) && Only(tags, [PositionOS, "positionWS", .. ObjectToWorld, .. View]))
		{
			return "positionVS";
		}
		if (tags.Contains(PositionOS) && ContainsAny(tags, ObjectToWorld) && Only(tags, [PositionOS, .. ObjectToWorld]))
		{
			return "positionWS";
		}
		if (tags.Contains(NormalOS) && (ContainsAny(tags, View) || ContainsAny(tags, InverseView))
			&& Only(tags, [NormalOS, .. ObjectToWorld, .. WorldToObject, .. View, .. InverseView]))
		{
			return "normalVS";
		}
		if (tags.Contains(NormalOS) && tags.Contains(TangentOS) && Only(tags, [NormalOS, TangentOS, "unity_WorldTransformParams", .. ObjectToWorld, .. WorldToObject]))
		{
			return "bitangentWS";
		}
		if (tags.Contains(NormalOS) && (ContainsAny(tags, ObjectToWorld) || ContainsAny(tags, WorldToObject)) && Only(tags, [NormalOS, .. ObjectToWorld, .. WorldToObject]))
		{
			return "normalWS";
		}
		if (tags.Contains(TangentOS) && ContainsAny(tags, ObjectToWorld) && Only(tags, [TangentOS, "unity_WorldTransformParams", .. ObjectToWorld]))
		{
			return "tangentWS";
		}
		if (ContainsAny(tags, SphericalHarmonics) && Only(tags, [.. SphericalHarmonics, NormalOS, "normalWS", .. ObjectToWorld, .. WorldToObject]))
		{
			return "ambientSH";
		}
		if (TryGetTextureCoordinates(tags) is { } uv)
		{
			return uv;
		}
		if (tags.Count == 1 && tags.Contains("color"))
		{
			return "color";
		}
		return null;
	}

	/// <summary>
	/// The name of texture coordinates copied from one coordinate input, or transformed by one tiling and offset parameter.
	/// </summary>
	private static string? TryGetTextureCoordinates(IReadOnlySet<string> tags)
	{
		string? input = null;
		string? scaleOffset = null;
		foreach (string tag in tags)
		{
			if (IsTextureCoordinateInput(tag))
			{
				if (input is not null)
				{
					return null;
				}
				input = tag;
			}
			else if (tag.EndsWith("_ST", StringComparison.Ordinal) || tag is "unity_LightmapST" or "unity_DynamicLightmapST")
			{
				if (scaleOffset is not null)
				{
					return null;
				}
				scaleOffset = tag;
			}
			else
			{
				return null;
			}
		}
		if (input is null)
		{
			return null;
		}
		return scaleOffset switch
		{
			null => input == "uv0" ? "uv" : input,
			"unity_LightmapST" => "lightmapUV",
			"unity_DynamicLightmapST" => "dynamicLightmapUV",
			_ when BaseColorTextures.Contains(scaleOffset[..^"_ST".Length], StringComparer.Ordinal) => "uv",
			_ => HlslIdentifiers.ToCamelCase(scaleOffset[..^"_ST".Length]) is { Length: > 0 } texture ? texture + "UV" : null,
		};
	}

	/// <summary>
	/// The fewest components a value with the name <see cref="Classify"/> gave can have: a scalar computed from a position
	/// is a distance or a test, not the position.
	/// </summary>
	public static int MinimumWidth(string name)
	{
		if (name == "fogFactor")
		{
			return 1;
		}
		if (name == "screenPos" || name.StartsWith("uv", StringComparison.Ordinal) || name.EndsWith("UV", StringComparison.Ordinal))
		{
			return 2;
		}
		return 3;
	}

	/// <summary>
	/// The parameter a direction is measured from: a value that subtracts it points the other way, so it is not the
	/// direction <see cref="Classify"/> named.
	/// </summary>
	public static IReadOnlyList<string> GetDirectionOrigins(string name)
	{
		return name switch
		{
			"viewDirWS" => ["_WorldSpaceCameraPos"],
			"lightVectorWS" => ["_AdditionalLightsPosition", "_WorldSpaceLightPos0"],
			_ => [],
		};
	}

	/// <summary>
	/// Whether an instruction subtracts its source <paramref name="index"/>: the source is negated, or is what a
	/// subtraction takes away.
	/// </summary>
	public static bool IsSubtracted(UsilInstruction instruction, int index)
	{
		return instruction.SrcOperands[index].Negative || (instruction.InstructionType == UsilInstructionType.Subtract && index == 1);
	}

	/// <summary>
	/// Whether a tag is a texture coordinate vertex input, <c>uv0</c> to <c>uv7</c>.
	/// </summary>
	public static bool IsTextureCoordinateInput(string tag)
	{
		return tag.Length == 3 && tag.StartsWith("uv", StringComparison.Ordinal) && tag[2] is >= '0' and <= '7';
	}

	/// <summary>
	/// The name of a value read from a texture or buffer: <c>baseColor</c> for the one sample of a material's base color
	/// texture, otherwise the resource's name with <paramref name="suffix"/>, such as <c>bumpMapSample</c>.
	/// </summary>
	/// <param name="resource">The resource's name.</param>
	/// <param name="suffix">What was read: <c>Sample</c>, <c>Texel</c>, <c>Value</c> or <c>Lod</c>.</param>
	/// <param name="isOnlySample">Whether this is the program's only sample of the resource.</param>
	public static string? ResourceValue(string resource, string suffix, bool isOnlySample)
	{
		if (isOnlySample && suffix == "Sample" && BaseColorTextures.Contains(resource, StringComparer.Ordinal))
		{
			return "baseColor";
		}
		string name = HlslIdentifiers.ToCamelCase(resource);
		return name.Length == 0 ? null : name + suffix;
	}

	/// <summary>
	/// What a vector stands for in lighting, from its name: <c>N</c> (normal), <c>L</c> (light direction), <c>V</c> (view
	/// direction) or <c>H</c> (half vector), or null.
	/// </summary>
	public static char? GetLightingRole(string name)
	{
		if (name.StartsWith("normal", StringComparison.Ordinal))
		{
			return 'N';
		}
		if (name.StartsWith("lightDir", StringComparison.Ordinal) || name is "_MainLightPosition" or "_WorldSpaceLightPos0")
		{
			return 'L';
		}
		if (name.StartsWith("viewDir", StringComparison.Ordinal))
		{
			return 'V';
		}
		if (name.StartsWith("halfDir", StringComparison.Ordinal))
		{
			return 'H';
		}
		return null;
	}

	/// <summary>
	/// The name of the dot product of two lighting vectors, such as <c>NdotL</c>, or null.
	/// </summary>
	public static string? DotProduct(char first, char second)
	{
		const string Order = "NLVH";
		if (first == second)
		{
			return null;
		}
		(char a, char b) = Order.IndexOf(first) <= Order.IndexOf(second) ? (first, second) : (second, first);
		return $"{a}dot{b}";
	}

	/// <summary>
	/// The name of a normalized vector, given the name of the vector: a light or view vector becomes a direction.
	/// </summary>
	public static string Normalized(string name)
	{
		return name.Contains("Vector", StringComparison.Ordinal) ? name.Replace("Vector", "Dir", StringComparison.Ordinal) : name;
	}

	private static bool Only(IReadOnlySet<string> tags, ReadOnlySpan<string> allowed)
	{
		foreach (string tag in tags)
		{
			if (!allowed.Contains(tag))
			{
				return false;
			}
		}
		return true;
	}

	private static bool ContainsAny(IReadOnlySet<string> tags, string[] names)
	{
		foreach (string name in names)
		{
			if (tags.Contains(name))
			{
				return true;
			}
		}
		return false;
	}
}
