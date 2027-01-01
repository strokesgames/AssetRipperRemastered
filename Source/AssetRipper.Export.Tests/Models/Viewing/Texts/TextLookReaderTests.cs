using AssetRipper.Assets.Generics;
using AssetRipper.Export.Modules.Models.Viewing;
using AssetRipper.Export.Modules.Models.Viewing.Texts;
using AssetRipper.Primitives;
using AssetRipper.SourceGenerated.Classes.ClassID_21;
using AssetRipper.SourceGenerated.Classes.ClassID_28;
using AssetRipper.SourceGenerated.Enums;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader.SerializedShader;
using AssetRipper.SourceGenerated.Subclasses.ColorRGBAf;
using AssetRipper.SourceGenerated.Subclasses.SerializedProperty;
using System.Numerics;

namespace AssetRipper.Export.Tests.Models.Viewing.Texts;

/// <summary>
/// How the letters of a material look.
/// </summary>
internal class TextLookReaderTests
{
	private readonly TextTestGame game = new();
	private readonly ITexture2D atlas;
	private readonly FontPage page;

	public TextLookReaderTests()
	{
		atlas = game.AddAtlas("Atlas", 64);
		page = new FontPage(new ViewerTexture(atlas, 0, false), new Vector2(512, 256));
	}

	[Test]
	public async Task APlainMaterialHasTheEdgeInTheMiddle()
	{
		IMaterial material = CreateMaterial(("_GradientScale", 10), ("_WeightBold", 0.75f), ("_OutlineWidth", 0));

		ViewerMaterial look = Read(material);

		using (Assert.Multiple())
		{
			await Assert.That(look.Text!.Picture).IsEqualTo(TextPicture.Distance);
			await Assert.That(look.Text.Size).IsEqualTo(new Vector2(512, 256));
			await Assert.That(look.Text.Slope).IsEqualTo(0.05f).Within(0.0001f);
			await Assert.That(look.Text.Weight).IsEqualTo(0);
			await Assert.That(look.Text.BoldWeight).IsEqualTo(0.75f / 4 * 0.9f / 2).Within(0.0001f);
			await Assert.That(look.Text.OutlineWidth).IsEqualTo(0);
			await Assert.That(look.Text.Shadow).IsNull();
			await Assert.That(look.Texture).IsEqualTo(page.Texture);
			await Assert.That(look.TilingAndOffset).IsEqualTo(new Vector4(1, 1, 0, 0));
			await Assert.That(look.IsUnlit).IsTrue();
			await Assert.That((look.SourceBlend, look.DestinationBlend, look.WritesDepth, look.Cull)).IsEqualTo((1, 10, false, 0));
		}
	}

	[Test]
	public async Task WidthsAreMadeSmallerSoThatTheyFitIntoThePicture()
	{
		// 0.6 + 0.4 + 0.75 / 4 is more than the picture has.
		IMaterial material = CreateMaterial(("_GradientScale", 10), ("_WeightBold", 0.75f), ("_FaceDilate", 0.6f), ("_OutlineWidth", 0.4f));
		float ratio = 0.9f / (0.6f + 0.4f + 0.1875f);

		TextLook look = Read(material).Text!;
		AddKeyword(material, "RATIOS_OFF");

		using (Assert.Multiple())
		{
			await Assert.That(look.Weight).IsEqualTo(0.6f * ratio / 2).Within(0.0001f);
			await Assert.That(look.OutlineWidth).IsEqualTo(0.4f * ratio).Within(0.0001f);
			await Assert.That(Read(material).Text!.OutlineWidth).IsEqualTo(0.4f).Within(0.0001f);
		}
	}

	[Test]
	public async Task TheSmallShaderOnlyHasALineWithItsSwitch()
	{
		IMaterial material = CreateMaterial(("_GradientScale", 10), ("_OutlineWidth", 0.2f));
		material.Shader_C21P!.ParsedForm!.Name = "TextMeshPro/Mobile/Distance Field";

		float off = Read(material).Text!.OutlineWidth;
		AddKeyword(material, "OUTLINE_ON");

		using (Assert.Multiple())
		{
			await Assert.That(off).IsEqualTo(0);
			await Assert.That(Read(material).Text!.OutlineWidth).IsGreaterThan(0);
		}
	}

	[Test]
	public async Task TheShadowIsOnlyThereWithItsSwitch()
	{
		IMaterial material = CreateMaterial(("_GradientScale", 10), ("_UnderlayOffsetX", 0.5f), ("_UnderlayOffsetY", -1), ("_UnderlaySoftness", 0.25f));
		SetColor(material, "_UnderlayColor", new Vector4(0, 0, 1, 0.5f));

		TextShadow? off = Read(material).Text!.Shadow;
		AddKeyword(material, "UNDERLAY_ON");
		TextShadow shadow = Read(material).Text!.Shadow!;

		// The usual weight of bold letters needs 0.1875 of the 9 pixels, and the shadow gets the rest.
		float ratio = (9 - 0.1875f * 9) / (10 * 1.25f);
		using (Assert.Multiple())
		{
			await Assert.That(off).IsNull();
			await Assert.That(shadow.Color).IsEqualTo(new Vector4(0, 0, 1, 0.5f));
			await Assert.That(shadow.Offset.X).IsEqualTo(-0.5f * ratio * 10 / 512).Within(0.00001f);
			await Assert.That(shadow.Offset.Y).IsEqualTo(1 * ratio * 10 / 256).Within(0.00001f);
			await Assert.That(shadow.Softness).IsEqualTo(0.25f * ratio).Within(0.0001f);
			await Assert.That(shadow.IsInner).IsFalse();
		}
	}

	[Test]
	public async Task TheColorIsTheOneOfTheFace()
	{
		IMaterial material = CreateMaterial();
		SetColor(material, "_Color", new Vector4(1, 0, 0, 1));
		SetColor(material, "_FaceColor", new Vector4(0, 1, 0, 0.5f));

		ViewerMaterial look = Read(material);

		using (Assert.Multiple())
		{
			await Assert.That(look.Color).IsEqualTo(new Vector4(0, 1, 0, 0.5f));
			await Assert.That(look.ColorProperty).IsEqualTo("_FaceColor");
		}
	}

	/// <remarks>
	/// Measured in Unity: 0.2 in such a color is drawn as 0.48, and in an ordinary color as 0.2.
	/// </remarks>
	[Test]
	public async Task ABrightColorOfALinearGameIsLightAlready()
	{
		IMaterial material = CreateMaterial(("_OutlineWidth", 0.1f));
		foreach (string name in (string[])["_FaceColor", "_OutlineColor", "_UnderlayColor"])
		{
			SetColor(material, name, new Vector4(0.2f, 1, 0, 0.2f));
			ISerializedProperty property = material.Shader_C21P!.ParsedForm!.PropInfo.Props.AddNew();
			property.Name = name;
			property.Flags = name is "_OutlineColor" ? 0 : (uint)SerializedPropertyFlag.HDR;
		}
		AddKeyword(material, "UNDERLAY_ON");

		ViewerMaterial look = Read(material);

		using (Assert.Multiple())
		{
			await Assert.That(look.Color.X).IsEqualTo(0.4845f).Within(0.0001f);
			await Assert.That(look.Color with { X = 0 }).IsEqualTo(new Vector4(0, 1, 0, 0.2f));
			await Assert.That(look.Text!.Shadow!.Color.X).IsEqualTo(0.4845f).Within(0.0001f);
			await Assert.That(look.Text.OutlineColor).IsEqualTo(new Vector4(0.2f, 1, 0, 0.2f));
		}
	}

	[Test]
	[Arguments("TextMeshPro/Distance Field", TextTestGame.Bitmap, TextPicture.Distance)]
	[Arguments("TextMeshPro/Mobile/Distance Field - Masking", TextTestGame.Bitmap, TextPicture.Distance)]
	[Arguments("TextMeshPro/Bitmap", TextTestGame.Distance, TextPicture.Cover)]
	[Arguments("TextMeshPro/Mobile/Bitmap", TextTestGame.Distance, TextPicture.Cover)]
	[Arguments("Game/Letters", TextTestGame.Bitmap, TextPicture.Cover)]
	[Arguments("Game/Letters", TextTestGame.Distance, TextPicture.Distance)]
	[Arguments("Game/Letters", 0, null)]
	public async Task TheShaderOfUnityOrTheFontSaysWhatThePixelsAre(string shader, int renderMode, TextPicture? expected)
	{
		TextFont font = new() { Picture = TextFontReader.GetPicture(renderMode) };
		IMaterial material = game.AddMaterial("Material", atlas, shader);

		await Assert.That(TextLookReader.GetPicture(material, font, page)).IsEqualTo(expected);
	}

	[Test]
	public async Task APictureWithColorsKeepsThem()
	{
		atlas.Format_C28E = TextureFormat.RGBA32;

		await Assert.That(TextLookReader.GetPicture(game.AddMaterial("Material", atlas, "TextMeshPro/Sprite"), new TextFont(), page)).IsEqualTo(TextPicture.Color);
	}

	/// <remarks>
	/// The numbers are the ones of Unity for a font with 9 pixels around each letter.
	/// </remarks>
	[Test]
	[Arguments(0f, 0f, 0f, 1.25f, 1.6875f)]
	[Arguments(0.3f, 0f, 0f, 3.95f, 1.6875f)]
	[Arguments(-0.3f, 0f, 0f, 1.25f, 1.6875f)]
	[Arguments(0f, 0.2f, 0f, 3.05f, 1.6875f)]
	[Arguments(0f, 0f, 0.4f, 4.85f, 1.6875f)]
	public async Task WidthsNeedPixelsAroundTheLetters(float dilate, float outline, float softness, float edge, float boldEdge)
	{
		IMaterial material = CreateMaterial(("_GradientScale", 10), ("_WeightBold", 0.75f), ("_FaceDilate", dilate), ("_OutlineWidth", outline), ("_OutlineSoftness", softness));
		TextFont font = new() { Padding = 9, Picture = TextPicture.Distance, Pages = [page] };

		(float actual, float actualBold) = TextLookReader.GetEdges(material, font);

		using (Assert.Multiple())
		{
			await Assert.That(actual).IsEqualTo(edge).Within(0.001f);
			await Assert.That(actualBold).IsEqualTo(boldEdge).Within(0.001f);
		}
	}

	private ViewerMaterial Read(IMaterial material)
	{
		return TextLookReader.Read(new TextMaterial(material, material, page, TextPicture.Distance, 9, false));
	}

	private IMaterial CreateMaterial(params (string Name, float Value)[] numbers)
	{
		IMaterial material = game.AddMaterial("Material", atlas);
		foreach ((string name, float value) in numbers)
		{
			material.SavedProperties_C21.Floats_AssetDictionary_Utf8String_Single!.Add(name, value);
		}
		return material;
	}

	private static void SetColor(IMaterial material, string name, Vector4 color)
	{
		AssetPair<Utf8String, ColorRGBAf> pair = material.SavedProperties_C21.Colors_AssetDictionary_Utf8String_ColorRGBAf!.AddNew();
		pair.Key = name;
		(pair.Value.R, pair.Value.G, pair.Value.B, pair.Value.A) = (color.X, color.Y, color.Z, color.W);
	}

	private static void AddKeyword(IMaterial material, string keyword)
	{
		material.ValidKeywords_C21!.Add(keyword);
	}
}
