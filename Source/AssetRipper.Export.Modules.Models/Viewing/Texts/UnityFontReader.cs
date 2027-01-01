using AssetRipper.Assets.Generics;
using AssetRipper.SourceGenerated.Classes.ClassID_128;
using AssetRipper.SourceGenerated.Classes.ClassID_21;
using AssetRipper.SourceGenerated.Classes.ClassID_28;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Subclasses.CharacterInfo;
using System.Numerics;

namespace AssetRipper.Export.Modules.Models.Viewing.Texts;

/// <summary>
/// Reads the fonts of Unity itself, which the text components from the time before TextMesh Pro use.
/// </summary>
/// <remarks>
/// Most of them are dynamic: they have the font file, and a picture that is empty until the game runs. The others have their letters in one size.
/// </remarks>
internal static class UnityFontReader
{
	/// <summary>
	/// The size of the letters that are made from a font file. The distance to their edge makes them sharp in all sizes.
	/// </summary>
	private const int LetterSize = 64;
	private const int LetterPadding = 7;

	/// <summary>
	/// Reads a font.
	/// </summary>
	/// <returns>Null when its letters have to be made and it has no size for them.</returns>
	public static TextFont? TryRead(IFont font)
	{
		bool isDynamic = font.CharacterRects.Count == 0;
		// People make fonts by hand and forget the size. The game does not scale the letters then.
		bool hasSize = font.FontSize > 0;
		float size = hasSize ? font.FontSize : 1;
		if (isDynamic && !hasSize || !float.IsFinite(size + font.Ascent + font.LineSpacing))
		{
			return null;
		}
		float scale = isDynamic ? LetterSize / size : 1;
		// Fonts for displays can end above their line, so this can be more than 0.
		float descent = font.Has_Descent() && float.IsFinite(font.Descent) ? font.Descent : Math.Min(font.Ascent - font.LineSpacing, 0);
		IMaterial? material = font.DefaultMaterialP;
		// The game draws with the picture of the material. A font from a font file has the same one itself, and one that was made by hand has none.
		ITexture2D? atlas = font.TextureP as ITexture2D ?? (isDynamic || material is null ? null : new MaterialProperties(material).GetTexture("_MainTex") as ITexture2D);
		TextFont result = new()
		{
			Name = font.Name.String,
			Asset = font,
			Face = new FontFace()
			{
				PointSize = size * scale,
				Ascent = font.Ascent * scale,
				Descent = descent * scale,
				LineHeight = font.LineSpacing * scale,
			},
			Atlas = atlas,
			Pages = [!isDynamic && atlas is { Width_C28: > 1, Height_C28: > 1 } && atlas.CheckAssetIntegrity() ? new FontPage(new ViewerTexture(atlas, 0, false), new Vector2(atlas.Width_C28, atlas.Height_C28)) : null],
			Picture = isDynamic ? TextPicture.Distance : TextPicture.Cover,
			Padding = isDynamic ? LetterPadding : 0,
			IsDynamic = isDynamic,
			HasSize = hasSize,
			Source = font.FontData.Length > 0 ? font : null,
			OldPairs = ReadPairs(font, scale),
		};
		if (atlas is not null)
		{
			AddLetters(result, font.CharacterRects, new Vector2(atlas.Width_C28, atlas.Height_C28));
		}
		return result;
	}

	private static Dictionary<(int First, int Second), float> ReadPairs(IFont font, float scale)
	{
		Dictionary<(int First, int Second), float> result = [];
		foreach ((AssetPair<ushort, ushort> pair, float value) in font.KerningValues)
		{
			if (float.IsFinite(value))
			{
				result.TryAdd((pair.Key, pair.Value), value * scale);
			}
		}
		return result;
	}

	private static void AddLetters(TextFont font, IEnumerable<ICharacterInfo> letters, Vector2 size)
	{
		foreach (ICharacterInfo letter in letters)
		{
			// Some letters lie on their side in the picture. Nothing here can turn them, so they count as letters without a picture.
			bool isTurned = letter.Has_Flipped() && letter.Flipped;
			// This rectangle begins at the bottom left of the letter, however it lies in the picture. Its height is below 0 for a letter that is upside
			// down there, and most of them are.
			Vector2 pictureSize = new Vector2(letter.Uv.Width, letter.Uv.Height) * size;
			FontLetter found = new(
				letter.Vert.X,
				Math.Max(letter.Vert.Y, letter.Vert.Y + letter.Vert.Height),
				letter.Has_Advance() ? letter.Advance : letter.Has_Width() ? letter.Width : 0,
				letter.Uv.X * size.X,
				letter.Uv.Y * size.Y,
				Math.Abs(letter.Vert.Width),
				Math.Abs(letter.Vert.Height),
				1,
				isTurned ? -1 : 0);
			font.Add(unchecked((int)letter.Index), letter.Index, found, pictureSize);
		}
	}
}
