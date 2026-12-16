using AssetRipper.ShaderDecompiler.ShaderGraph.Expressions;
using AssetRipper.ShaderDecompiler.ShaderLab;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader.SerializedShader;
using AssetRipper.SourceGenerated.Subclasses.SerializedProperty;
using AssetRipper.SourceGenerated.Subclasses.SerializedShader;

namespace AssetRipper.ShaderDecompiler.ShaderGraph.Properties;

/// <summary>
/// Rebuilds the blackboard from the shader's property block and its <c>UnityPerMaterial</c> constant buffer.
/// </summary>
/// <remarks>
/// <para>
/// The properties the Universal target adds by itself (render state, queue control and the lightmap arrays) are left out,
/// because Shader Graph adds them again on import; their values become target settings instead. Every other property keeps its
/// reference name, display name, type and default, so materials that use the shader keep their values.
/// </para>
/// <para>
/// The property block only says "Vector", so the width of a vector property comes from its declaration in
/// <c>UnityPerMaterial</c> (Shader Graph declares Vector2 as float2). Members of <c>UnityPerMaterial</c> that are not in the
/// property block are properties that were not exposed; they are added as such.
/// </para>
/// </remarks>
internal static class GraphPropertyReader
{
	/// <summary>
	/// The properties the Universal target injects.
	/// </summary>
	public static readonly HashSet<string> InjectedProperties = new(StringComparer.Ordinal)
	{
		"_WorkflowMode", "_CastShadows", "_ReceiveShadows", "_Surface", "_Blend", "_AlphaClip", "_BlendModePreserveSpecular",
		"_SrcBlend", "_DstBlend", "_SrcBlendAlpha", "_DstBlendAlpha", "_ZWrite", "_ZWriteControl", "_ZTest", "_Cull",
		"_AlphaToMask", "_QueueOffset", "_QueueControl", "unity_Lightmaps", "unity_LightmapsInd", "unity_ShadowMasks",
	};

	/// <summary>
	/// Reads the blackboard.
	/// </summary>
	/// <param name="shader">The parsed shader.</param>
	/// <param name="perMaterialWidths">The component count of each <c>UnityPerMaterial</c> member, from the programs.</param>
	/// <param name="passKeywords">Every keyword the passes were compiled with.</param>
	/// <param name="keywords">The boolean keywords that belong to the graph.</param>
	/// <param name="notes">Notes for the report.</param>
	/// <param name="injected">The properties the target adds, which are left out; <see cref="InjectedProperties"/> when null.</param>
	public static List<GraphProperty> Read(ISerializedShader shader, IReadOnlyDictionary<string, int> perMaterialWidths, IReadOnlySet<string> passKeywords,
		List<GraphKeyword> keywords, List<string> notes, IReadOnlySet<string>? injected = null)
	{
		IReadOnlySet<string> targetProperties = injected ?? InjectedProperties;
		List<GraphProperty> properties = [];
		HashSet<string> seen = new(StringComparer.Ordinal);
		foreach (ISerializedProperty serialized in shader.PropInfo.Props)
		{
			string name = serialized.Name.String;
			if (targetProperties.Contains(name) || !seen.Add(name))
			{
				continue;
			}
			string? keyword = GetToggleKeyword(serialized);
			if (keyword is not null)
			{
				keywords.Add(new GraphKeyword(keyword, serialized.Description.String, false, false, serialized.DefValue_0_ != 0));
				if (!passKeywords.Contains(keyword))
				{
					notes.Add($"Keyword {keyword} was not found in the compiled variants; it is kept as a keyword without effect.");
				}
				continue;
			}
			GraphProperty? property = Convert(serialized, perMaterialWidths, notes);
			if (property is not null)
			{
				properties.Add(property);
			}
		}

		foreach ((string name, int width) in perMaterialWidths.OrderBy(p => p.Key, StringComparer.Ordinal))
		{
			if (seen.Contains(name) || ProgramInterpreter.IsTextureDerivedName(name) || targetProperties.Contains(name))
			{
				continue;
			}
			GraphPropertyType type = width switch
			{
				1 => GraphPropertyType.Float,
				2 => GraphPropertyType.Vector2,
				3 => GraphPropertyType.Vector3,
				_ => GraphPropertyType.Vector4,
			};
			GraphProperty hidden = new(name, name.TrimStart('_'), type);
			hidden.Exposed = false;
			properties.Add(hidden);
			seen.Add(name);
			notes.Add($"{name} is in UnityPerMaterial but not in the property block; it is added as a property that is not exposed, with a zero default.");
		}
		return properties;
	}

	/// <summary>
	/// The keyword a <c>[Toggle(KEYWORD)]</c> property switches, or null. Shader Graph writes a boolean keyword whose name ends
	/// in <c>_ON</c> as <c>[Toggle] NAME</c>, which switches <c>NAME_ON</c>.
	/// </summary>
	public static string? GetToggleKeyword(ISerializedProperty property)
	{
		foreach (Utf8String attribute in property.Attributes)
		{
			string text = attribute.String;
			if (string.Equals(text, "Toggle", StringComparison.Ordinal))
			{
				return property.Name.String + "_ON";
			}
			if (text.StartsWith("Toggle(", StringComparison.Ordinal) && text.EndsWith(')'))
			{
				string keyword = text["Toggle(".Length..^1].Trim();
				return keyword.Length > 0 ? keyword : null;
			}
		}
		return null;
	}

	private static bool HasAttribute(ISerializedProperty property, string name)
	{
		return property.Attributes.Any(a => string.Equals(a.String, name, StringComparison.Ordinal));
	}

	private static GraphProperty? Convert(ISerializedProperty serialized, IReadOnlyDictionary<string, int> perMaterialWidths, List<string> notes)
	{
		string name = serialized.Name.String;
		string display = serialized.Description.String.Length > 0 ? serialized.Description.String : name;
		SerializedPropertyFlag flags = serialized.GetFlags();
		float[] vector = [serialized.DefValue_0_, serialized.DefValue_1_, serialized.DefValue_2_, serialized.DefValue_3_];
		GraphProperty property;
		switch (serialized.GetType_())
		{
			case SerializedPropertyType.Color:
				property = new GraphProperty(name, display, GraphPropertyType.Color);
				property.Value = vector;
				property.Hdr = (flags & SerializedPropertyFlag.HDR) != 0;
				property.IsMain = (flags & SerializedPropertyFlag.MainColor) != 0;
				break;
			case SerializedPropertyType.Vector:
				{
					int width = perMaterialWidths.TryGetValue(name, out int declared) ? declared : 4;
					GraphPropertyType type = width switch
					{
						2 => GraphPropertyType.Vector2,
						3 => GraphPropertyType.Vector3,
						_ => GraphPropertyType.Vector4,
					};
					property = new GraphProperty(name, display, type);
					property.Value = vector;
				}
				break;
			case SerializedPropertyType.Range:
				property = new GraphProperty(name, display, GraphPropertyType.Slider);
				property.Value = [serialized.DefValue_0_];
				property.RangeMin = serialized.DefValue_1_;
				property.RangeMax = serialized.DefValue_2_;
				break;
			case SerializedPropertyType.Int:
				property = new GraphProperty(name, display, GraphPropertyType.Integer);
				// Unity stores the default of an Integer property as the bits of an int in the float field.
				property.Value = [ShaderLabNumbers.ReadIntegerDefault(serialized.DefValue_0_)];
				break;
			case SerializedPropertyType.Texture:
				{
					GraphPropertyType type = serialized.DefTexture.TexDim switch
					{
						3 => GraphPropertyType.Texture3D,
						4 => GraphPropertyType.Cubemap,
						5 => GraphPropertyType.Texture2DArray,
						_ => GraphPropertyType.Texture2D,
					};
					property = new GraphProperty(name, display, type);
					property.IsMain = (flags & SerializedPropertyFlag.MainTexture) != 0;
					property.UseTilingAndOffset = type == GraphPropertyType.Texture2D && (flags & SerializedPropertyFlag.NoScaleOffset) == 0;
					property.DefaultTextureType = serialized.DefTexture.DefaultName.String switch
					{
						"black" => 1,
						"grey" or "gray" => 2,
						"bump" => 3,
						"linearGrey" => 4,
						"red" => 5,
						_ => 0,
					};
					if ((flags & SerializedPropertyFlag.NonModifiableTextureData) != 0)
					{
						property.WasEmbeddedTexture = true;
						property.Hidden = true;
						notes.Add($"{name} was a texture set inside a node; it becomes a hidden property without a texture, so assign the texture again.");
					}
				}
				break;
			default:
				if (HasAttribute(serialized, "ToggleUI"))
				{
					property = new GraphProperty(name, display, GraphPropertyType.Boolean);
					property.Value = [serialized.DefValue_0_ != 0 ? 1 : 0];
				}
				else
				{
					property = new GraphProperty(name, display, GraphPropertyType.Float);
					property.Value = [serialized.DefValue_0_];
					if (serialized.Attributes.Any(a => a.String.StartsWith("KeywordEnum(", StringComparison.Ordinal) || a.String.StartsWith("Enum(", StringComparison.Ordinal)))
					{
						notes.Add($"{name} drives an enum keyword or enum drawer; it is kept as a plain Float property.");
					}
				}
				break;
		}
		property.Hidden |= (flags & SerializedPropertyFlag.HideInInspector) != 0;
		if ((flags & SerializedPropertyFlag.Gamma) != 0)
		{
			notes.Add($"{name} has the [Gamma] attribute, which Shader Graph cannot express.");
		}
		return property;
	}
}
