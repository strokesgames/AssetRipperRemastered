using AssetRipper.Assets.Generics;
using AssetRipper.Export.Modules.Models.Viewing.Texts;
using AssetRipper.SourceGenerated.Classes.ClassID_128;
using AssetRipper.SourceGenerated.Classes.ClassID_28;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Subclasses.CharacterInfo;
using System.Numerics;

namespace AssetRipper.Export.Tests.Models.Viewing.Texts;

/// <summary>
/// The fonts of Unity itself. The numbers have the same signs as in a project made with Unity 2022.3.
/// </summary>
internal class UnityFontReaderTests
{
	private readonly TextTestGame game = new();
	private readonly IFont font;

	public UnityFontReaderTests()
	{
		font = game.Game.Collection.CreateFont();
		font.FontSize = 16;
		font.Ascent = 14;
		font.Descent = -3;
		font.LineSpacing = 18;
		font.TextureP = game.AddAtlas("Font Texture", 128);
	}

	[Test]
	[Arguments(-3f, -12f)]
	[Arguments(3f, 12f)]
	public async Task ALineCanEndAboveOrBelowTheLetters(float descent, float expected)
	{
		font.Descent = descent;

		FontFace face = UnityFontReader.TryRead(font)!.Face;

		// The letters are made in four times the size.
		await Assert.That((face.PointSize, face.Ascent, face.Descent, face.LineHeight)).IsEqualTo((64f, 56f, expected, 72f));
	}

	[Test]
	public async Task PairsHaveTheSizeOfTheLetters()
	{
		AssetPair<AssetPair<ushort, ushort>, float> pair = font.KerningValues.AddNew();
		(pair.Key.Key, pair.Key.Value, pair.Value) = ('A', 'V', -1);

		await Assert.That(UnityFontReader.TryRead(font)!.OldPairs[('A', 'V')]).IsEqualTo(-4f);
	}

	[Test]
	[Arguments(0.25f, 0.125f, 32f, 16f)]
	[Arguments(0.375f, -0.125f, 48f, -16f)]
	public async Task TheBottomOfALetterIsWhereItsPictureBegins(float y, float height, float expectedBottom, float expectedHeight)
	{
		ICharacterInfo letter = font.CharacterRects.AddNew();
		letter.Index = 'a';
		letter.Advance = 9;
		(letter.Uv.X, letter.Uv.Y, letter.Uv.Width, letter.Uv.Height) = (0.5f, y, 0.0625f, height);
		// From the top to the bottom.
		(letter.Vert.X, letter.Vert.Y, letter.Vert.Width, letter.Vert.Height) = (1, 12, 8, -16);

		TextFont result = UnityFontReader.TryRead(font)!;
		result.Find('a', out FoundLetter found);

		using (Assert.Multiple())
		{
			await Assert.That(result.Picture).IsEqualTo(TextPicture.Cover);
			await Assert.That(found.Letter).IsEqualTo(new FontLetter(1, 12, 9, 64, expectedBottom, 8, 16, 1, 0));
			await Assert.That(found.PictureSize).IsEqualTo(new Vector2(8, expectedHeight));
		}
	}

	/// <summary>
	/// A font that somebody has made by hand often has no size, and its picture is only in its material.
	/// </summary>
	[Test]
	public async Task AFontCanHaveItsPictureInTheMaterial()
	{
		ITexture2D picture = game.AddAtlas("Hand Made", 64);
		font.TextureP = null;
		font.FontSize = 0;
		font.DefaultMaterialP = game.AddMaterial("Hand Made", picture, "GUI/Text Shader");

		TextFont? withoutLetters = UnityFontReader.TryRead(font);
		ICharacterInfo letter = font.CharacterRects.AddNew();
		letter.Index = 'a';
		(letter.Uv.Width, letter.Uv.Height) = (1, 1);
		(letter.Vert.Width, letter.Vert.Height) = (64, -64);
		TextFont withLetters = UnityFontReader.TryRead(font)!;

		using (Assert.Multiple())
		{
			await Assert.That(withoutLetters).IsNull().Because("nobody knows how large its letters would be");
			await Assert.That(withLetters.Atlas).IsSameReferenceAs(picture);
			await Assert.That(withLetters.HasSize).IsFalse();
			await Assert.That(withLetters.Find('a', out FoundLetter found)).IsEqualTo(TextProblem.None);
			await Assert.That(found.PictureSize).IsEqualTo(new Vector2(64));
		}
	}
}
