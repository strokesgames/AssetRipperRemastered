using AssetRipper.SourceGenerated.Classes.ClassID_114;
using AssetRipper.SourceGenerated.Classes.ClassID_128;
using AssetRipper.SourceGenerated.Classes.ClassID_189;
using AssetRipper.SourceGenerated.Classes.ClassID_21;
using AssetRipper.SourceGenerated.Classes.ClassID_28;
using AssetRipper.SourceGenerated.Extensions;
using System.Numerics;

namespace AssetRipper.Export.Modules.Models.Viewing.Texts;

/// <summary>
/// Reads the font assets of TextMesh Pro.
/// </summary>
/// <remarks>
/// Since version 1.1.0 of these assets, a character has the number of a glyph, and the glyph has the picture. Before that,
/// both were one thing, and their places in the picture started at the top.
/// </remarks>
internal static class TextFontReader
{
	private const int DynamicPopulation = 1;
	private const int SystemPopulation = 2;

	private const int BitmapBit = 16;
	private const int HardBit = 2;
	private const int DistanceBits = 32 | 64;
	private const int ColorBit = 65536;

	/// <summary>
	/// The place of bold letters in the list of fonts for each weight, which has one for each hundred.
	/// </summary>
	private const int BoldWeight = 7;
	private const int RegularWeight = 4;

	/// <summary>
	/// Reads a font.
	/// </summary>
	/// <returns>Null when its fields cannot be read, or it has no size.</returns>
	public static TextFont? TryRead(IMonoBehaviour asset)
	{
		if (TextFields.TryRead(asset) is not { } fields)
		{
			return null;
		}
		TextFont? font = fields.GetFields("m_FaceInfo") is { } face && face.GetNumber("m_PointSize") > 0
			? ReadNew(asset, fields, face)
			: fields.GetFields("m_fontInfo") is { } info && info.GetNumber("PointSize") > 0
				? ReadOld(asset, fields, info)
				: null;
		return font is { Face.PointSize: > 0 } ? font : null;
	}

	private static TextFont ReadNew(IMonoBehaviour asset, TextFields fields, TextFields face)
	{
		Vector2 size = new(fields.GetInteger("m_AtlasWidth"), fields.GetInteger("m_AtlasHeight"));
		IReadOnlyList<ITexture2D?> textures = fields.GetAssets<ITexture2D>("m_AtlasTextures");
		int population = fields.GetInteger("m_AtlasPopulationMode");
		IReadOnlyList<IMonoBehaviour?> fallbacks = fields.GetNamedAssets<IMonoBehaviour>("m_FallbackFontAssetTable");
		TextFields[] weights = fields.GetList("m_FontWeightTable").ToArray();
		TextFont font = new()
		{
			Name = asset.Name.String,
			Asset = asset,
			Face = new FontFace()
			{
				PointSize = face.GetNumber("m_PointSize"),
				Scale = GetScale(face.GetNumber("m_Scale", 1)),
				LineHeight = face.GetNumber("m_LineHeight"),
				Ascent = face.GetNumber("m_AscentLine"),
				CapHeight = face.GetNumber("m_CapLine"),
				Baseline = face.GetNumber("m_Baseline"),
				Descent = face.GetNumber("m_DescentLine"),
				SuperscriptOffset = face.GetNumber("m_SuperscriptOffset"),
				SuperscriptSize = GetScale(face.GetNumber("m_SuperscriptSize", 1)),
				SubscriptOffset = face.GetNumber("m_SubscriptOffset"),
				SubscriptSize = GetScale(face.GetNumber("m_SubscriptSize", 1)),
				UnderlineOffset = face.GetNumber("m_UnderlineOffset"),
				UnderlineThickness = face.GetNumber("m_UnderlineThickness"),
				StrikethroughOffset = face.GetNumber("m_StrikethroughOffset"),
				StrikethroughThickness = face.GetNumber("m_StrikethroughThickness"),
				TabWidth = face.GetNumber("m_TabWidth"),
			},
			// The name changed with version 3.2 of the package.
			Material = fields.GetAsset<IMaterial>("m_Material") ?? fields.GetAsset<IMaterial>("material"),
			Atlas = textures.FirstOrDefault(static texture => texture is not null),
			Pages = textures.Select(texture => CreatePage(texture, size)).ToArray(),
			Picture = GetPicture(fields.GetInteger("m_AtlasRenderMode")),
			HasHardPixels = (fields.GetInteger("m_AtlasRenderMode") & (BitmapBit | HardBit)) == (BitmapBit | HardBit),
			Padding = int.Clamp(fields.GetInteger("m_AtlasPadding"), 0, 1000),
			LetterSpacing = fields.GetNumber("normalSpacingOffset"),
			BoldSpacing = fields.GetNumber("boldSpacing"),
			BoldWidth = fields.GetNumber("boldStyle", 0.75f),
			Lean = fields.GetInteger("italicStyle"),
			TabSize = fields.GetInteger("tabSize", 10),
			IsDynamic = population is DynamicPopulation or SystemPopulation,
			IsFromSystem = population is SystemPopulation,
			Source = fields.GetAsset<IFont>("m_SourceFontFile"),
			Fallbacks = fallbacks.Count > 0 ? fallbacks : fields.GetNamedAssets<IMonoBehaviour>("fallbackFontAssets"),
			Typefaces = (GetTypeface(weights, RegularWeight, "italicTypeface"), GetTypeface(weights, BoldWeight, "regularTypeface"), GetTypeface(weights, BoldWeight, "italicTypeface")),
		};
		AddLetters(font, fields);
		AddPairs(font, fields);
		return font;
	}

	private static void AddLetters(TextFont font, TextFields fields)
	{
		Dictionary<int, (FontLetter Letter, Vector2 PictureSize)> glyphs = [];
		foreach (TextFields glyph in fields.GetList("m_GlyphTable"))
		{
			if (glyph.GetFields("m_Metrics") is not { } metrics || glyph.GetFields("m_GlyphRect") is not { } rect)
			{
				continue;
			}
			FontLetter letter = new(
				metrics.GetNumber("m_HorizontalBearingX"),
				metrics.GetNumber("m_HorizontalBearingY"),
				metrics.GetNumber("m_HorizontalAdvance"),
				rect.GetInteger("m_X"),
				rect.GetInteger("m_Y"),
				metrics.GetNumber("m_Width"),
				metrics.GetNumber("m_Height"),
				glyph.GetNumber("m_Scale", 1),
				glyph.GetInteger("m_AtlasIndex"));
			glyphs.TryAdd(glyph.GetInteger("m_Index"), (letter, new Vector2(rect.GetInteger("m_Width"), rect.GetInteger("m_Height"))));
		}
		foreach (TextFields character in fields.GetList("m_CharacterTable"))
		{
			int index = character.GetInteger("m_GlyphIndex");
			if (glyphs.TryGetValue(index, out (FontLetter Letter, Vector2 PictureSize) found))
			{
				font.Add(character.GetInteger("m_Unicode"), unchecked((uint)index), found.Letter with { Scale = found.Letter.Scale * character.GetNumber("m_Scale", 1) }, found.PictureSize);
			}
		}
	}

	private static void AddPairs(TextFont font, TextFields fields)
	{
		if (fields.GetFields("m_FontFeatureTable") is not { } features)
		{
			return;
		}
		foreach (TextFields pair in features.GetList("m_GlyphPairAdjustmentRecords"))
		{
			if (pair.GetFields("m_FirstAdjustmentRecord") is not { } first || pair.GetFields("m_SecondAdjustmentRecord") is not { } second)
			{
				continue;
			}
			(Vector2 firstPlace, float firstAdvance) = GetAdjustment(first);
			(Vector2 secondPlace, float secondAdvance) = GetAdjustment(second);
			font.AddPair(unchecked((uint)first.GetInteger("m_GlyphIndex")), unchecked((uint)second.GetInteger("m_GlyphIndex")), new LetterPair(firstPlace, firstAdvance, secondPlace, secondAdvance));
		}
	}

	private static (Vector2 Place, float Advance) GetAdjustment(TextFields record)
	{
		return record.GetFields("m_GlyphValueRecord") is { } value
			? (new Vector2(value.GetNumber("m_XPlacement"), value.GetNumber("m_YPlacement")), value.GetNumber("m_XAdvance"))
			: default;
	}

	private static TextFont ReadOld(IMonoBehaviour asset, TextFields fields, TextFields info)
	{
		ITexture2D? atlas = fields.GetAsset<ITexture2D>("atlas");
		float width = info.GetNumber("AtlasWidth");
		float height = info.GetNumber("AtlasHeight");
		TextFields[] weights = fields.GetList("fontWeights").ToArray();
		TextFont font = new()
		{
			Name = asset.Name.String,
			Asset = asset,
			Face = new FontFace()
			{
				PointSize = info.GetNumber("PointSize"),
				Scale = GetScale(info.GetNumber("Scale", 1)),
				LineHeight = info.GetNumber("LineHeight"),
				Ascent = info.GetNumber("Ascender"),
				CapHeight = info.GetNumber("CapHeight"),
				Baseline = info.GetNumber("Baseline"),
				Descent = info.GetNumber("Descender"),
				SuperscriptOffset = info.GetNumber("SuperscriptOffset"),
				SuperscriptSize = GetScale(info.GetNumber("SubSize", 1)),
				SubscriptOffset = info.GetNumber("SubscriptOffset"),
				SubscriptSize = GetScale(info.GetNumber("SubSize", 1)),
				UnderlineOffset = info.GetNumber("Underline"),
				UnderlineThickness = info.GetNumber("UnderlineThickness"),
				StrikethroughOffset = info.GetNumber("strikethrough"),
				StrikethroughThickness = info.GetNumber("strikethroughThickness"),
				TabWidth = info.GetNumber("TabWidth"),
			},
			Material = fields.GetAsset<IMaterial>("material"),
			Atlas = atlas,
			Pages = [CreatePage(atlas, new Vector2(width, height))],
			Padding = int.Clamp(ShaderState.ToInt32(info.GetNumber("Padding")), 0, 1000),
			LetterSpacing = fields.GetNumber("normalSpacingOffset"),
			BoldSpacing = fields.GetNumber("boldSpacing"),
			BoldWidth = fields.GetNumber("boldStyle", 0.75f),
			Lean = fields.GetInteger("italicStyle"),
			TabSize = fields.GetInteger("tabSize", 10),
			Fallbacks = fields.GetNamedAssets<IMonoBehaviour>("fallbackFontAssets"),
			Typefaces = (GetTypeface(weights, RegularWeight, "italicTypeface"), GetTypeface(weights, BoldWeight, "regularTypeface"), GetTypeface(weights, BoldWeight, "italicTypeface")),
		};
		foreach (TextFields glyph in fields.GetList("m_glyphInfoList"))
		{
			int character = glyph.GetInteger("id");
			FontLetter letter = new(
				glyph.GetNumber("xOffset"),
				glyph.GetNumber("yOffset"),
				glyph.GetNumber("xAdvance"),
				glyph.GetNumber("x"),
				height - glyph.GetNumber("y") - glyph.GetNumber("height"),
				glyph.GetNumber("width"),
				glyph.GetNumber("height"),
				glyph.GetNumber("scale", 1),
				0);
			font.Add(character, unchecked((uint)character), letter, new Vector2(letter.Width, letter.Height));
		}
		if (fields.GetFields("m_kerningInfo") is { } kerning)
		{
			foreach (TextFields pair in kerning.GetList("kerningPairs"))
			{
				LetterPair moved = new(default, pair.GetNumber("xOffset", pair.GetNumber("XadvanceOffset")), default, 0);
				font.AddPair(GetCharacter(pair, "m_FirstGlyph", "AscII_Left"), GetCharacter(pair, "m_SecondGlyph", "AscII_Right"), moved);
			}
		}
		return font;

		static uint GetCharacter(TextFields pair, string name, string oldName)
		{
			return unchecked((uint)(pair.Has(name) ? pair.GetInteger(name) : pair.GetInteger(oldName)));
		}
	}

	/// <summary>
	/// The asset of a font for one weight.
	/// </summary>
	private static IMonoBehaviour? GetTypeface(TextFields[] weights, int weight, string name)
	{
		return weight < weights.Length ? weights[weight].GetAsset<IMonoBehaviour>(name) : null;
	}

	/// <summary>
	/// A size of 0 is a field that nobody filled.
	/// </summary>
	private static float GetScale(float value)
	{
		return value == 0 ? 1 : value;
	}

	private static FontPage? CreatePage(IImageTexture? texture, Vector2 size)
	{
		// Dynamic fonts are often saved with a picture of one pixel. The game makes a larger one when it needs the first letter.
		return texture is ITexture2D { Width_C28: > 1, Height_C28: > 1 } picture && picture.CheckAssetIntegrity()
			? new FontPage(new ViewerTexture(texture, 0, false), size is { X: > 0, Y: > 0 } ? size : new Vector2(picture.Width_C28, picture.Height_C28))
			: null;
	}

	/// <summary>
	/// Turns the number of the render mode into what the pixels are.
	/// </summary>
	/// <returns>Null for a number that has none of the known bits.</returns>
	internal static TextPicture? GetPicture(int renderMode)
	{
		return renderMode switch
		{
			<= 0 => null,
			_ when (renderMode & ColorBit) != 0 => TextPicture.Color,
			_ when (renderMode & DistanceBits) != 0 => TextPicture.Distance,
			_ when (renderMode & BitmapBit) != 0 => TextPicture.Cover,
			_ => null,
		};
	}
}
