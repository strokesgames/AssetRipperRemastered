using AssetRipper.Export.Modules.Textures;
using AssetRipper.Primitives;
using AssetRipper.SourceGenerated.Classes.ClassID_189;
using AssetRipper.SourceGenerated.Classes.ClassID_21;
using AssetRipper.SourceGenerated.Classes.ClassID_28;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader.SerializedShader;
using System.Numerics;

namespace AssetRipper.Export.Modules.Models.Viewing.Texts;

/// <summary>
/// What makes the look of the letters from one picture.
/// </summary>
/// <param name="Look">The material of the text, or null when it has none.</param>
/// <param name="FontMaterial">The material of the font that the letters come from. It knows how far the distances in the picture reach.</param>
/// <param name="Page">The picture.</param>
/// <param name="Picture">What the pixels are.</param>
/// <param name="Padding">The pixels around each letter that belong to it.</param>
/// <param name="HasHardPixels">Whether every pixel is either in a letter or not.</param>
internal readonly record struct TextMaterial(IMaterial? Look, IMaterial? FontMaterial, FontPage Page, TextPicture Picture, int Padding, bool HasHardPixels);

/// <summary>
/// Finds out how the shader of a material draws letters.
/// </summary>
/// <remarks>
/// Only the shaders of TextMesh Pro are known by their names. For all others, the font says what the pixels are, and the widths and colors come from
/// the usual properties.
/// </remarks>
internal static class TextLookReader
{
	private const string UnityPrefix = "TextMeshPro/";
	private const string MobilePrefix = "TextMeshPro/Mobile/";
	private const string FaceColor = "_FaceColor";
	private const string OrdinaryColor = "_Color";
	private const string FontTexture = "_MainTex";
	private const string OutlineWidth = "_OutlineWidth";
	private const string OutlineColor = "_OutlineColor";
	private const string OutlineKeyword = "OUTLINE_ON";
	private const string ShadowKeyword = "UNDERLAY_ON";
	private const string InnerShadowKeyword = "UNDERLAY_INNER";
	private const string NoRatiosKeyword = "RATIOS_OFF";

	/// <summary>
	/// The pixels around a letter that the game draws when its material needs none.
	/// </summary>
	private const float SmoothEdge = 1.25f;
	/// <summary>
	/// The same for a picture that has no distances.
	/// </summary>
	private const float PixelEdge = 1;

	private const int BlendOne = 1;
	private const int BlendOneMinusSourceAlpha = 10;
	private const int CullOff = 0;
	private const int TransparentQueue = 3000;

	/// <summary>
	/// Finds out what the pixels of a font are.
	/// </summary>
	/// <param name="material">The material that draws them.</param>
	/// <param name="font">The font.</param>
	/// <param name="page">The picture.</param>
	/// <returns>Null when neither the shader nor the font says it.</returns>
	public static TextPicture? GetPicture(IMaterial? material, TextFont font, FontPage page)
	{
		string shader = ShaderState.Read(material?.Shader_C21P).Name;
		if (shader.StartsWith(UnityPrefix, StringComparison.Ordinal))
		{
			if (shader.Contains("Distance Field", StringComparison.Ordinal))
			{
				return TextPicture.Distance;
			}
			if (shader.Contains("Bitmap", StringComparison.Ordinal) || shader.Contains("Sprite", StringComparison.Ordinal))
			{
				return HasColors(page.Texture.Texture) ? TextPicture.Color : TextPicture.Cover;
			}
		}
		return font.Picture is TextPicture.Cover && HasColors(page.Texture.Texture) ? TextPicture.Color : font.Picture;
	}

	/// <summary>
	/// Finds out how many pixels around a letter the game draws.
	/// </summary>
	/// <param name="material">The material that draws them.</param>
	/// <param name="font">The font.</param>
	/// <returns>The pixels for each letter, and the ones that bold letters have in addition.</returns>
	public static (float Edge, float BoldEdge) GetEdges(IMaterial? material, TextFont font)
	{
		if (font.Pages.FirstOrDefault(static page => page is not null) is not { } page || GetPicture(material, font, page) is not TextPicture.Distance)
		{
			return (PixelEdge, 0);
		}
		TextLook look = Read(new TextMaterial(material, material, page, TextPicture.Distance, font.Padding, false)).Text!;
		float reach = font.Padding + 1;
		float face = Math.Max(2 * look.Weight, 0);
		float widest = face + look.Softness + look.OutlineWidth;
		if (look.Shadow is { IsInner: false } shadow)
		{
			Vector2 offset = Vector2.Abs(shadow.Offset) * page.Size / reach;
			widest = Math.Max(widest, face + 2 * (shadow.Weight - look.Weight) + shadow.Softness + Math.Max(offset.X, offset.Y));
		}
		float bold = font.BoldWidth / 4 * GetRatio(material is null ? null : new MaterialProperties(material), GetKeywords(material), reach) * reach;
		return (Math.Min(widest * reach + SmoothEdge, Math.Max(reach - bold, 0)), bold);
	}

	private static bool HasColors(IImageTexture texture)
	{
		return texture is ITexture2D picture && !picture.Format_C28E.HasOneChannel();
	}

	/// <summary>
	/// Reads the look.
	/// </summary>
	public static ViewerMaterial Read(TextMaterial text)
	{
		IMaterial? material = text.Look ?? text.FontMaterial;
		ViewerMaterial look = MaterialReader.Read(material);
		MaterialProperties? properties = material is null ? null : new MaterialProperties(material);
		ShaderState shader = ShaderState.Read(material?.Shader_C21P);
		if (properties is null || shader.GetDrawingPass(properties) is null)
		{
			// This is how all shaders of TextMesh Pro draw. It is also for a material whose shader is not in the game.
			look = look with
			{
				SourceBlend = BlendOne,
				DestinationBlend = BlendOneMinusSourceAlpha,
				Cull = CullOff,
				WritesDepth = false,
				Queue = TransparentQueue,
			};
		}
		Colors colors = new(properties, shader, material is not null && !GameColorSpace.IsGamma(material));
		(string? colorName, Vector4 color) = GetFaceColor(colors);
		return look with
		{
			Color = color,
			ColorProperty = colorName,
			Texture = text.Page.Texture,
			TextureProperty = FontTexture,
			TilingAndOffset = new Vector4(1, 1, 0, 0),
			Cutoff = 0,
			IsUnlit = true,
			Text = text.Picture is TextPicture.Distance
				? ReadDistance(text, properties, colors, GetKeywords(material))
				: ReadPixels(text, properties, colors),
		};
	}

	private static (string? Name, Vector4 Color) GetFaceColor(Colors colors)
	{
		foreach (string name in (ReadOnlySpan<string>)[FaceColor, OrdinaryColor])
		{
			if (colors.Shader.Declares(name) && colors.Get(name) is { } color)
			{
				return (name, color);
			}
		}
		return (null, Vector4.One);
	}

	/// <summary>
	/// Reads the look of letters that are pixels.
	/// </summary>
	/// <remarks>
	/// The shaders of TextMesh Pro have no line around them, but games have own ones. Its width is in pixels of the picture there.
	/// </remarks>
	private static TextLook ReadPixels(TextMaterial text, MaterialProperties? properties, Colors colors)
	{
		ShaderState shader = colors.Shader;
		TextLook look = new()
		{
			Picture = text.Picture,
			Size = text.Page.Size,
			// From one pixel to the next one, these change from nothing to everything.
			Slope = text.HasHardPixels ? 1 : 0,
		};
		if (text.Picture is not TextPicture.Cover || !shader.IsReadable || !shader.Declares(OutlineWidth) || !shader.Declares(OutlineColor))
		{
			return look;
		}
		return look with
		{
			OutlineWidth = Math.Max(GetNumber(properties, OutlineWidth, 0), 0),
			OutlineColor = colors.Get(OutlineColor) ?? Vector4.UnitW,
		};
	}

	private static TextLook ReadDistance(TextMaterial text, MaterialProperties? properties, Colors colors, HashSet<string> keywords)
	{
		MaterialProperties? fontProperties = text.FontMaterial is null ? properties : new MaterialProperties(text.FontMaterial);
		float reach = GetNumber(fontProperties, "_GradientScale", text.Padding + 1);
		if (reach < 1)
		{
			reach = text.Padding + 1;
		}
		float weight = GetNumber(fontProperties, "_WeightNormal", 0) / 4;
		float boldWeight = GetNumber(fontProperties, "_WeightBold", 0.75f) / 4;
		float face = GetNumber(properties, "_FaceDilate", 0);
		float outline = Math.Max(GetNumber(properties, OutlineWidth, 0), 0);
		float softness = Math.Max(GetNumber(properties, "_OutlineSoftness", 0), 0);

		// The game calculates again how far the widths can go without leaving the picture, so what the file has saved does not count.
		bool hasRatios = !keywords.Contains(NoRatiosKeyword);
		float largestWeight = Math.Max(weight, boldWeight);
		float ratio = hasRatios ? GetRatio(reach, largestWeight + face + outline + softness) : 1;
		bool hasOutline = !colors.Shader.Name.StartsWith(MobilePrefix, StringComparison.Ordinal) || keywords.Contains(OutlineKeyword);
		return new TextLook()
		{
			Picture = TextPicture.Distance,
			Size = text.Page.Size,
			Slope = 1 / (2 * reach * Math.Max(1 + GetNumber(properties, "_Sharpness", 0), 0.1f)),
			Weight = (weight + face) * ratio / 2,
			BoldWeight = (boldWeight + face) * ratio / 2,
			Softness = softness * ratio,
			OutlineWidth = hasOutline ? outline * ratio : 0,
			OutlineColor = colors.Get(OutlineColor) ?? Vector4.UnitW,
			Shadow = keywords.Contains(ShadowKeyword) || keywords.Contains(InnerShadowKeyword)
				? ReadShadow(text, properties, colors, reach, (largestWeight + face) * (reach - 1), hasRatios, (weight + face) * ratio / 2, keywords.Contains(InnerShadowKeyword))
				: null,
		};
	}

	/// <summary>
	/// What the game multiplies all widths with, so that they fit into the pixels around a letter.
	/// </summary>
	/// <param name="reach">How far the distances in the picture go, in pixels.</param>
	/// <param name="widths">All widths together.</param>
	private static float GetRatio(float reach, float widths)
	{
		return (reach - 1) / (reach * Math.Max(1, widths));
	}

	private static float GetRatio(MaterialProperties? properties, HashSet<string> keywords, float reach)
	{
		float weight = Math.Max(GetNumber(properties, "_WeightNormal", 0), GetNumber(properties, "_WeightBold", 0.75f)) / 4;
		float widths = weight + GetNumber(properties, "_FaceDilate", 0) + Math.Max(GetNumber(properties, OutlineWidth, 0), 0) + Math.Max(GetNumber(properties, "_OutlineSoftness", 0), 0);
		return keywords.Contains(NoRatiosKeyword) ? 1 : GetRatio(reach, widths);
	}

	private static TextShadow ReadShadow(TextMaterial text, MaterialProperties? properties, Colors colors, float reach, float used, bool hasRatios, float weight, bool isInner)
	{
		float x = GetNumber(properties, "_UnderlayOffsetX", 0);
		float y = GetNumber(properties, "_UnderlayOffsetY", 0);
		float dilate = GetNumber(properties, "_UnderlayDilate", 0);
		float softness = Math.Max(GetNumber(properties, "_UnderlaySoftness", 0), 0);
		float ratio = hasRatios
			? Math.Max(0, reach - 1 - used) / (reach * Math.Max(1, Math.Max(Math.Abs(x), Math.Abs(y)) + dilate + softness))
			: 1;
		return new TextShadow(
			colors.Get("_UnderlayColor") ?? new Vector4(0, 0, 0, 0.5f),
			-new Vector2(x, y) * ratio * reach / Vector2.Max(text.Page.Size, Vector2.One),
			weight + dilate * ratio / 2,
			softness * ratio,
			isInner);
	}

	private static float GetNumber(MaterialProperties? properties, string name, float defaultValue)
	{
		return properties is not null && properties.TryGetNumber(name, out float value) && float.IsFinite(value) ? value : defaultValue;
	}

	private static Vector4 Finite(Vector4 value)
	{
		return new Vector4(ViewerFormat.Finite(value.X), ViewerFormat.Finite(value.Y), ViewerFormat.Finite(value.Z), ViewerFormat.Finite(value.W));
	}

	/// <summary>
	/// The switches of the shader that a material has on.
	/// </summary>
	private static HashSet<string> GetKeywords(IMaterial? material)
	{
		HashSet<string> result = new(StringComparer.Ordinal);
		if (material is null)
		{
			return result;
		}
		if (material.Has_ValidKeywords_C21())
		{
			result.UnionWith(material.ValidKeywords_C21.Select(static keyword => keyword.String));
		}
		// The shader of the game can be another one than the one for which Unity sorted these.
		if (material.Has_InvalidKeywords_C21())
		{
			result.UnionWith(material.InvalidKeywords_C21.Select(static keyword => keyword.String));
		}
		if (material.Has_ShaderKeywords_C21_Utf8String())
		{
			result.UnionWith(material.ShaderKeywords_C21_Utf8String.String.Split(' ', StringSplitOptions.RemoveEmptyEntries));
		}
		if (material.Has_ShaderKeywords_C21_AssetList_Utf8String())
		{
			result.UnionWith(material.ShaderKeywords_C21_AssetList_Utf8String.Select(static keyword => keyword.String));
		}
		return result;
	}

	/// <summary>
	/// The colors of a material as people see them.
	/// </summary>
	/// <remarks>
	/// In a linear game, Unity turns the color of an ordinary property into light. A property for bright colors has light in it already. The
	/// package TextMesh Pro 3 declares all its colors like that, and the one of Unity 6 none of them.
	/// </remarks>
	private readonly record struct Colors(MaterialProperties? Properties, ShaderState Shader, bool IsLinear)
	{
		/// <returns>Null when the material does not have it.</returns>
		public Vector4? Get(string name)
		{
			if (Properties is null || !Properties.TryGetColor(name, out Vector4 color))
			{
				return null;
			}
			bool isLight = IsLinear && Shader.GetProperty(name) is { } property && property.GetFlags().IsHDR();
			return isLight ? StoredColor.FromLight(Finite(color)) : Finite(color);
		}
	}
}
