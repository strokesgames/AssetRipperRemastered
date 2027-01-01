using AssetRipper.Export.Modules.Textures;
using AssetRipper.SourceGenerated.Classes.ClassID_187;
using AssetRipper.SourceGenerated.Classes.ClassID_189;
using AssetRipper.SourceGenerated.Classes.ClassID_21;
using AssetRipper.SourceGenerated.Classes.ClassID_28;
using AssetRipper.SourceGenerated.Classes.ClassID_89;
using AssetRipper.SourceGenerated.Enums;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader.SerializedShader;
using AssetRipper.SourceGenerated.Subclasses.SerializedShaderFloatValue;
using System.Numerics;

namespace AssetRipper.Export.Modules.Models.Viewing;

/// <summary>
/// Finds the look of a material.
/// </summary>
/// <remarks>
/// The program of a shader is not run, so this only says what the shader itself says: which picture and which color is the main
/// one, how it blends, and what it hides. When it does not say which picture that is, there is none. A noise or a mask on
/// a wall is worse than a plain color.
/// </remarks>
public static class MaterialReader
{
	/// <summary>
	/// The usual names of the main picture, for shaders that do not mark one.
	/// </summary>
	private static readonly string[] TextureNames =
	[
		"_BaseMap",
		"_BaseColorMap",
		"_MainTex",
		"_UnlitColorMap",
		"_BaseMap_Atlas",
		"_BaseTexture",
		"_Albedo",
		"_AlbedoMap",
		"_Diffuse",
		"_DiffuseMap",
		"_MainTexture",
		"_Texture",
		"_Texture2D",
	];

	/// <summary>
	/// The usual names of the main color, for shaders that do not mark one.
	/// </summary>
	private static readonly string[] ColorNames =
	[
		"_BaseColor",
		"_Color",
		"_TintColor",
		"_MainColor",
		"_FaceColor",
	];

	/// <summary>
	/// The names of Unity's own shaders without light. The word alone says nothing, many games have an own "Unlit" that calculates light.
	/// </summary>
	private static readonly string[] UnlitShaders =
	[
		"Unlit/",
		"Universal Render Pipeline/Unlit",
		"Universal Render Pipeline/Particles/Unlit",
		"HDRP/Unlit",
		"Particles/Standard Unlit",
		"Sprites/",
		"UI/",
		"Skybox/",
		"Mobile/Particles",
		"Legacy Shaders/Particles",
	];

	/// <summary>
	/// The names of Unity's own shaders with light.
	/// </summary>
	private static readonly string[] UnityShaders =
	[
		"Standard (",
		"Universal Render Pipeline/",
		"HDRP/",
		"Legacy Shaders/",
		"Particles/",
		"Mobile/",
	];

	private const string SpriteTextureName = "_MainTex";
	private const string LayerSuffix = "Slice";
	private const string LayerSourceSuffix = "SliceSource";
	private const string CutoutRenderType = "TransparentCutout";
	private const string CutoffName = "_Cutoff";
	private const string RenderTypeTag = "RenderType";

	/// <summary>
	/// The value of a slice source for the third part of the first texture coordinate. With 0, the material has the number.
	/// </summary>
	private const int LayerFromMesh = 1;

	private const int BlendZero = 0;
	private const int BlendOne = 1;
	private const int BlendSourceAlpha = 5;
	private const int BlendOneMinusSourceAlpha = 10;
	private const int LastBlend = 10;
	private const int CullOff = 0;
	private const int CullBack = 2;
	private const int FirstCutoutQueue = 2450;
	private const int LastCutoutQueue = 2499;
	private const int TransparentQueue = 3000;
	private const float DefaultCutoff = 0.5f;

	/// <summary>
	/// The alpha of a material that is transparent in a way that only its shader knows.
	/// </summary>
	private const float UnknownAlpha = 0.5f;

	/// <summary>
	/// Reads a material of a mesh.
	/// </summary>
	/// <param name="material">The material, or null for <see cref="ViewerMaterial.Default"/>.</param>
	/// <param name="layer">The layer of the texture array that the mesh asks for, or null for the one of the material.</param>
	public static ViewerMaterial Read(IMaterial? material, int? layer = null)
	{
		if (material is null)
		{
			return ViewerMaterial.Default;
		}

		MaterialProperties properties = new(material);
		ShaderState shader = ShaderState.Read(material.Shader_C21P);
		ViewerMaterial look = ReadColorAndState(material, properties, shader);

		if (FindTexture(properties, shader) is not { } name || properties.GetTexture(name) is not { } texture)
		{
			return look;
		}
		return look with
		{
			Texture = new ViewerTexture(texture, GetLayer(texture, layer ?? GetNumberOfLayer(name, properties, shader)), false),
			TextureProperty = name,
			LayerCoordinate = GetLayerCoordinate(texture, name, properties, shader),
			TilingAndOffset = Finite(properties.GetTilingAndOffset(name)),
			Cutoff = GetCutoff(material, properties, shader, look.Queue, GetFormat(texture)),
		};
	}

	/// <summary>
	/// Whether something with a material can be seen. Games have masks that only say where something else is drawn.
	/// </summary>
	/// <param name="material">The material, or null for <see cref="ViewerMaterial.Default"/>.</param>
	public static bool IsVisible(IMaterial? material)
	{
		return material is null || ShaderState.Read(material.Shader_C21P).WritesColor(new MaterialProperties(material));
	}

	/// <summary>
	/// Makes the look of a sprite: its own picture with the blending of the material.
	/// </summary>
	/// <remarks>
	/// A sprite has no normals, so light never changes it here.
	/// </remarks>
	/// <param name="material">The material of the renderer.</param>
	/// <param name="texture">The picture of the sprite.</param>
	public static ViewerMaterial ReadForSprite(IMaterial? material, ITexture2D? texture)
	{
		// This is how Unity's own sprite shader draws. It is also for a material whose shader is not in the game.
		ViewerMaterial look = ViewerMaterial.Default with
		{
			Name = material?.Name.String ?? "",
			Color = Vector4.One,
			SourceBlend = BlendOne,
			DestinationBlend = BlendOneMinusSourceAlpha,
			Cull = CullOff,
			WritesDepth = false,
			Queue = TransparentQueue,
		};
		float cutoff = 0;
		if (material is not null)
		{
			MaterialProperties properties = new(material);
			ShaderState shader = ShaderState.Read(material.Shader_C21P);
			look = shader.GetDrawingPass(properties) is null
				? look with { Shader = shader.Name, Pipeline = shader.Pipeline }
				: ReadColorAndState(material, properties, shader);
			cutoff = texture is null ? 0 : GetCutoff(material, properties, shader, look.Queue, texture.Format_C28E);
		}

		return look with
		{
			Texture = texture is null ? null : new ViewerTexture(texture, 0, false),
			TextureProperty = texture is null ? null : SpriteTextureName,
			Cutoff = cutoff,
			IsUnlit = true,
		};
	}

	private static ViewerMaterial ReadColorAndState(IMaterial material, MaterialProperties properties, ShaderState shader)
	{
		string? colorName = FindColor(properties, shader);
		Vector4 color = colorName is null ? Vector4.One : Finite(GetColor(colorName, properties, shader));
		ViewerMaterial look = ViewerMaterial.Default with
		{
			Name = material.Name,
			Shader = shader.Name,
			Pipeline = shader.Pipeline,
			Color = color,
			ColorProperty = colorName,
			Queue = material.Has_CustomRenderQueue_C21() && material.CustomRenderQueue_C21 >= 0 ? material.CustomRenderQueue_C21 : shader.Queue,
			IsUnlit = UnlitShaders.Any(name => shader.Name.StartsWith(name, StringComparison.Ordinal)),
			HasOnlyBakedLight = shader.HasOnlyBakedLight && !IsShaderOfUnity(shader.Name),
		};
		if (shader.GetDrawingPass(properties) is not { } pass)
		{
			return look;
		}

		int sourceBlend = GetNumber(pass.RtBlend0.SourceBlend, LastBlend, BlendOne);
		int destinationBlend = GetNumber(pass.RtBlend0.DestinationBlend, LastBlend, BlendZero);
		if (color.W == 0 && sourceBlend == BlendSourceAlpha && !IsShaderOfUnity(shader.Name))
		{
			// The game shows this material, so its shader does not take the alpha from here. Water and windows are often like this.
			color.W = UnknownAlpha;
		}
		return look with
		{
			Color = color,
			SourceBlend = sourceBlend,
			DestinationBlend = destinationBlend,
			Cull = GetNumber(pass.Culling, CullBack, CullBack),
			WritesDepth = ShaderState.ToInt32(shader.GetNumber(pass.ZWrite, properties)) != 0,
		};

		int GetNumber(ISerializedShaderFloatValue value, int maximum, int defaultValue)
		{
			int number = ShaderState.ToInt32(shader.GetNumber(value, properties));
			return number >= 0 && number <= maximum ? number : defaultValue;
		}
	}

	/// <summary>
	/// Whether the alpha of the main color is really the one that is drawn.
	/// </summary>
	private static bool IsShaderOfUnity(string name)
	{
		return name == "Standard"
			|| UnityShaders.Any(start => name.StartsWith(start, StringComparison.Ordinal))
			|| UnlitShaders.Any(start => name.StartsWith(start, StringComparison.Ordinal));
	}

	private static string? FindColor(MaterialProperties properties, ShaderState shader)
	{
		return shader.GetPropertyWithFlag(SerializedPropertyFlag.MainColor)
			?? ColorNames.FirstOrDefault(name => shader.Declares(name) && (shader.IsReadable || properties.TryGetColor(name, out _)));
	}

	private static Vector4 GetColor(string name, MaterialProperties properties, ShaderState shader)
	{
		return properties.TryGetColor(name, out Vector4 color) ? color : shader.GetDefaultColor(name) ?? Vector4.One;
	}

	private static string? FindTexture(MaterialProperties properties, ShaderState shader)
	{
		string? main = shader.GetPropertyWithFlag(SerializedPropertyFlag.MainTexture);
		if (main is not null && IsPicture(main, properties, shader))
		{
			return main;
		}

		// A shader can have a second place for its picture, for example in a texture array. But a hidden property beside a
		// marked one is only there for old materials, like _MainTex in Unity's Lit shader.
		return TextureNames.FirstOrDefault(name => shader.Declares(name)
			&& !(main is not null && shader.IsHidden(name))
			&& IsPicture(name, properties, shader));
	}

	/// <summary>
	/// Whether a material has a flat texture with colors in a property.
	/// </summary>
	private static bool IsPicture(string name, MaterialProperties properties, ShaderState shader)
	{
		if (shader.GetProperty(name) is { } property && property.GetFlags().IsNormal())
		{
			return false;
		}
		return properties.GetTexture(name) switch
		{
			ICubemap => false,
			ITexture2D texture => !texture.Format_C28E.HasOneChannel() && !texture.LightmapFormat_C28E.IsNormalmap(),
			ITexture2DArray array => !GetFormat(array).HasOneChannel(),
			_ => false,
		};
	}

	/// <summary>
	/// A shader that uses a texture array gets the number of the layer from a property with the same name and "Slice" behind it.
	/// </summary>
	private static int GetNumberOfLayer(string name, MaterialProperties properties, ShaderState shader)
	{
		return ShaderState.ToInt32(shader.GetNumber(name + LayerSuffix, properties, 0));
	}

	/// <summary>
	/// The closest layer that exists, like on the graphics card.
	/// </summary>
	internal static int GetLayer(IImageTexture texture, int layer)
	{
		return texture is ITexture2DArray { Depth: > 0 } array ? int.Clamp(layer, 0, array.Depth - 1) : 0;
	}

	/// <summary>
	/// A shader for meshes that were combined gets the number of the layer from the mesh. It has a property with "SliceSource" behind the name for that.
	/// </summary>
	private static int? GetLayerCoordinate(IImageTexture texture, string name, MaterialProperties properties, ShaderState shader)
	{
		string source = name + LayerSourceSuffix;
		return texture is ITexture2DArray && shader.Declares(source) && ShaderState.ToInt32(shader.GetNumber(source, properties, 0)) == LayerFromMesh ? 0 : null;
	}

	/// <summary>
	/// The least alpha that is drawn, or 0 when all pixels are.
	/// </summary>
	private static float GetCutoff(IMaterial material, MaterialProperties properties, ShaderState shader, int queue, TextureFormat format)
	{
		// Many materials have the switch on without a picture that has holes.
		if (!format.HasAlpha() || !IsCutout(material, properties, shader, queue))
		{
			return 0;
		}
		float cutoff = shader.Declares(CutoffName) ? shader.GetNumber(CutoffName, properties, DefaultCutoff) : DefaultCutoff;
		return float.IsNaN(cutoff) ? DefaultCutoff : float.Clamp(cutoff, 0, 1);
	}

	private static bool IsCutout(IMaterial material, MaterialProperties properties, ShaderState shader, int queue)
	{
		string renderType = material.Has_StringTagMap_C21() ? ShaderState.FindTag(material.StringTagMap_C21, RenderTypeTag) : "";
		if (renderType.Length == 0)
		{
			renderType = shader.RenderType;
		}
		return string.Equals(renderType, CutoutRenderType, StringComparison.OrdinalIgnoreCase)
			|| queue is >= FirstCutoutQueue and <= LastCutoutQueue
			|| IsOn("_AlphaClip")
			|| IsOn("_AlphaCutoffEnable");

		bool IsOn(string name) => shader.Declares(name) && shader.GetNumber(name, properties, 0) == 1;
	}

	private static TextureFormat GetFormat(IImageTexture texture)
	{
		return texture switch
		{
			ITexture2D texture2D => texture2D.Format_C28E,
			ITexture2DArray array when TextureLevels.TryCreate(array, 0, out TextureLevels? levels, out _) => levels.StoredFormat,
			_ => default,
		};
	}

	private static Vector4 Finite(Vector4 value)
	{
		return new Vector4(ViewerFormat.Finite(value.X), ViewerFormat.Finite(value.Y), ViewerFormat.Finite(value.Z), ViewerFormat.Finite(value.W));
	}
}
