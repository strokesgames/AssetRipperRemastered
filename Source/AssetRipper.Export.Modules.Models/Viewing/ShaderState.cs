using AssetRipper.Assets.Generics;
using AssetRipper.Primitives;
using AssetRipper.SourceGenerated.Classes.ClassID_48;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader.SerializedShader;
using AssetRipper.SourceGenerated.Subclasses.SerializedPass;
using AssetRipper.SourceGenerated.Subclasses.SerializedProperty;
using AssetRipper.SourceGenerated.Subclasses.SerializedShader;
using AssetRipper.SourceGenerated.Subclasses.SerializedShaderFloatValue;
using AssetRipper.SourceGenerated.Subclasses.SerializedShaderState;
using AssetRipper.SourceGenerated.Subclasses.SerializedSubShader;
using System.Globalization;
using System.Numerics;

namespace AssetRipper.Export.Modules.Models.Viewing;

/// <summary>
/// What a shader says about itself: its properties, and the state of the pass that draws the object.
/// </summary>
/// <remarks>
/// The programs of the shader are not looked at. Before Unity 5.5 a shader is only a text, so nothing is known about it.
/// </remarks>
internal sealed class ShaderState
{
	private const string LightModeTag = "LightMode";
	private const string QueueTag = "Queue";
	private const string RenderPipelineTag = "RenderPipeline";
	private const string RenderTypeTag = "RenderType";

	private const int GeometryQueue = 2000;
	private const int MaxQueueOffset = 5000;
	private const int CullFront = 1;

	/// <summary>
	/// Unity's mask is alpha 1, blue 2, green 4 and red 8.
	/// </summary>
	private const int ColorBits = 2 | 4 | 8;

	/// <summary>
	/// The passes that draw something else than the object as a player sees it, by their tag LightMode.
	/// </summary>
	private static readonly HashSet<string> OtherLightModes = new(StringComparer.OrdinalIgnoreCase)
	{
		"ShadowCaster",
		"DepthOnly",
		"DepthNormals",
		"DepthNormalsOnly",
		"DepthForwardOnly",
		"Meta",
		"MotionVectors",
		"SceneSelectionPass",
		"ScenePickingPass",
		"Picking",
		"GBuffer",
		"UniversalGBuffer",
		"XRMotionVectors",
		// These are in front of the pass Forward in HDRP's shaders.
		"DistortionVectors",
		"TransparentDepthPrepass",
		"TransparentBackface",
		"TransparentDepthPostpass",
		"RayTracingPrepass",
		"FullScreenDebug",
	};

	/// <summary>
	/// Shader Graph writes Lit or Unlit into this tag.
	/// </summary>
	private const string MaterialTypeTag = "UniversalMaterialType";

	private const string LightmapKeyword = "LIGHTMAP_ON";

	/// <summary>
	/// How the keywords begin that Unity gives a shader for the sun, for lamps, for their shadows and for light probes.
	/// </summary>
	private static readonly string[] LampKeywords =
	[
		"_MAIN_LIGHT",
		"_ADDITIONAL_LIGHT",
		"_FORWARD_PLUS",
		"_CLUSTER_LIGHT",
		"_LIGHT_LAYERS",
		"_LIGHT_COOKIES",
		"_SHADOWS_",
		"_MIXED_LIGHTING",
		"EVALUATE_SH",
		"PROBE_VOLUMES",
		"SHADOWS_",
		"DIRECTIONAL",
		"POINT",
		"SPOT",
		"LIGHTPROBE_SH",
		"VERTEXLIGHT_ON",
	];

	private readonly Dictionary<string, ISerializedProperty> properties = new(StringComparer.Ordinal);
	private readonly ISerializedSubShader? subShader;

	private ShaderState(string name)
	{
		Name = name;
	}

	private ShaderState(ISerializedShader shader) : this(shader.Name.String)
	{
		// The first property wins, as in Unity.
		foreach (ISerializedProperty property in shader.PropInfo.Props)
		{
			properties.TryAdd(property.Name.String, property);
		}

		if (shader.SubShaders.Count > 0)
		{
			subShader = shader.SubShaders[0];
		}
		IsReadable = shader.SubShaders.Count > 0 || properties.Count > 0;

		if (shader.Has_KeywordNames())
		{
			string[] keywords = shader.KeywordNames.Select(static keyword => keyword.String).ToArray();
			HasOnlyBakedLight = keywords.Contains(LightmapKeyword, StringComparer.Ordinal)
				&& !keywords.Any(static keyword => LampKeywords.Any(start => keyword.StartsWith(start, StringComparison.Ordinal)))
				&& GetTag(MaterialTypeTag).Length == 0;
		}
	}

	/// <summary>
	/// The name of the shader.
	/// </summary>
	public string Name { get; }

	/// <summary>
	/// Whether anything else than the name is known.
	/// </summary>
	public bool IsReadable { get; }

	/// <summary>
	/// Whether the shader knows light maps and none of the keywords for lamps, so nothing else gives it light. Without a light map
	/// it shows its picture as it is. Unity stores the keywords since 2021.2.
	/// </summary>
	/// <remarks>
	/// This is never true for shaders that were made with Shader Graph. They have no keywords for lamps either when they are called
	/// unlit, but more than half of those in one game calculate with the direction and the color of the sun themselves.
	/// </remarks>
	public bool HasOnlyBakedLight { get; }

	/// <summary>
	/// The tag RenderPipeline: empty, UniversalPipeline or HDRenderPipeline.
	/// </summary>
	public string Pipeline => GetTag(RenderPipelineTag);

	/// <summary>
	/// The tag RenderType.
	/// </summary>
	public string RenderType => GetTag(RenderTypeTag);

	/// <summary>
	/// The queue for materials that have no own one.
	/// </summary>
	public int Queue => ParseQueue(GetTag(QueueTag));

	/// <summary>
	/// Reads a shader. A missing one is like one about which nothing is known.
	/// </summary>
	public static ShaderState Read(IShader? shader)
	{
		if (shader is null)
		{
			return new ShaderState("");
		}
		return shader.Has_ParsedForm() ? new ShaderState(shader.ParsedForm) : new ShaderState(shader.Name.String);
	}

	/// <summary>
	/// Whether the shader has a property. Everything counts when nothing is known about the shader.
	/// </summary>
	public bool Declares(string name)
	{
		return !IsReadable || properties.ContainsKey(name);
	}

	/// <summary>
	/// Finds a property.
	/// </summary>
	public ISerializedProperty? GetProperty(string name)
	{
		return properties.GetValueOrDefault(name);
	}

	/// <summary>
	/// Whether the shader does not show a property to people.
	/// </summary>
	public bool IsHidden(string name)
	{
		return GetProperty(name)?.GetFlags().IsHideInInspector() ?? false;
	}

	/// <summary>
	/// Finds the property that the shader itself calls the main texture or the main color.
	/// </summary>
	public string? GetPropertyWithFlag(SerializedPropertyFlag flag)
	{
		return properties.Values.FirstOrDefault(property => (property.GetFlags() & flag) != 0)?.Name.String;
	}

	/// <summary>
	/// Finds the state of the pass that draws an object: the first one that writes color and is not for shadows, depth or the like.
	/// </summary>
	/// <remarks>
	/// A pass that hides the front draws an outline or the inside of something, so it only counts when there is no other one.
	/// </remarks>
	public ISerializedShaderState? GetDrawingPass(MaterialProperties material)
	{
		ISerializedShaderState[] passes = subShader?.Passes.Where(pass => IsDrawingPass(pass, material)).Select(static pass => pass.State).ToArray() ?? [];
		return passes.FirstOrDefault(pass => ToInt32(GetNumber(pass.Culling, material)) != CullFront) ?? passes.FirstOrDefault();
	}

	/// <summary>
	/// Whether the shader can put anything into the picture. Masks only write into the stencil buffer or the depth buffer.
	/// </summary>
	/// <remarks>
	/// Everything counts that is not known to write nothing, because something too much in the picture is better than something that is missing.
	/// </remarks>
	public bool WritesColor(MaterialProperties material)
	{
		return subShader is null
			|| subShader.Passes.Count == 0
			|| subShader.Passes.Any(pass => pass.GetType_() is not SerializedPassType.Pass || HasColorBits(pass, material));
	}

	/// <summary>
	/// The value of a part of the state. It is a number, or the name of a property of the material.
	/// </summary>
	public float GetNumber(ISerializedShaderFloatValue value, MaterialProperties material)
	{
		return value.HasName ? GetNumber(value.Name.String, material, value.Value) : value.Value;
	}

	/// <summary>
	/// The value of a property: the one of the material, else the one that the shader begins with.
	/// </summary>
	public float GetNumber(string name, MaterialProperties material, float defaultValue)
	{
		if (material.TryGetNumber(name, out float value))
		{
			return value;
		}
		return GetProperty(name)?.DefValue_0_ ?? defaultValue;
	}

	/// <summary>
	/// The color that a property has in a new material.
	/// </summary>
	public Vector4? GetDefaultColor(string name)
	{
		return GetProperty(name) is { } property
			? new Vector4(property.DefValue_0_, property.DefValue_1_, property.DefValue_2_, property.DefValue_3_)
			: null;
	}

	/// <summary>
	/// Turns the text of the tag Queue into a number, for example <c>Transparent-50</c>.
	/// </summary>
	internal static int ParseQueue(string text)
	{
		int sign = text.AsSpan().IndexOfAny('+', '-');
		ReadOnlySpan<char> name = (sign < 0 ? text : text.AsSpan(0, sign)).Trim();
		int offset = sign >= 0 && int.TryParse(text.AsSpan(sign + 1).Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int number)
			? int.Min(number, MaxQueueOffset)
			: 0;
		int queue = name switch
		{
			_ when name.Equals("Background", StringComparison.OrdinalIgnoreCase) => 1000,
			_ when name.Equals("AlphaTest", StringComparison.OrdinalIgnoreCase) => 2450,
			_ when name.Equals("GeometryLast", StringComparison.OrdinalIgnoreCase) => 2500,
			_ when name.Equals("Transparent", StringComparison.OrdinalIgnoreCase) => 3000,
			_ when name.Equals("Overlay", StringComparison.OrdinalIgnoreCase) => 4000,
			_ => GeometryQueue,
		};
		return sign >= 0 && text[sign] == '-' ? queue - offset : queue + offset;
	}

	private bool IsDrawingPass(ISerializedPass pass, MaterialProperties material)
	{
		return pass.GetType_() is SerializedPassType.Pass
			&& !OtherLightModes.Contains(FindTag(pass.State.Tags.Tags, LightModeTag))
			&& HasColorBits(pass, material);
	}

	private bool HasColorBits(ISerializedPass pass, MaterialProperties material)
	{
		return (ToInt32(GetNumber(pass.State.RtBlend0.ColMask, material)) & ColorBits) != 0;
	}

	/// <summary>
	/// Turns a number of a state into an integer. A damaged one is 0.
	/// </summary>
	public static int ToInt32(float value)
	{
		return value is > int.MinValue and < int.MaxValue ? (int)value : 0;
	}

	private string GetTag(string name)
	{
		return subShader is null ? "" : FindTag(subShader.Tags.Tags, name);
	}

	/// <summary>
	/// Finds the value of a tag, or an empty text.
	/// </summary>
	public static string FindTag(AssetDictionary<Utf8String, Utf8String> tags, string name)
	{
		foreach ((Utf8String key, Utf8String value) in tags)
		{
			if (string.Equals(key.String, name, StringComparison.OrdinalIgnoreCase))
			{
				return value.String;
			}
		}
		return "";
	}
}
