using AssetRipper.Export.Modules.Models.Viewing;
using AssetRipper.Export.Modules.Models.Viewing.Texts;
using AssetRipper.Export.Tests.Models.Viewing.Scene;
using AssetRipper.SourceGenerated;
using AssetRipper.SourceGenerated.Classes.ClassID_102;
using AssetRipper.SourceGenerated.Classes.ClassID_128;
using AssetRipper.SourceGenerated.Classes.ClassID_23;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using AssetRipper.SourceGenerated.Enums;
using AssetRipper.SourceGenerated.Extensions;
using System.Numerics;

namespace AssetRipper.Export.Tests.Models.Viewing.Texts;

/// <summary>
/// The colors of texts in a linear game, and letters that only the font file has.
/// </summary>
/// <remarks>
/// Measured in pictures of Unity: a component that gives its color to the mesh as it is looks brighter than its color in the file, because the
/// shader takes the number as light.
/// </remarks>
internal class SceneTextColorsTests
{
	private const float Stored = 0.2f;
	private const float Brighter = 0.4845f;

	private readonly TextTestGame game = new();
	private readonly ITransform root;

	public SceneTextColorsTests()
	{
		root = game.Game.CreateObject("Root");
	}

	[Test]
	[Arguments("m_enableWordWrapping", Brighter)]
	[Arguments("m_TextWrappingMode", Stored)]
	public async Task OnlyTheOldPackageMakesTextsInTheSceneBrighter(string wrapping, float expected)
	{
		ScriptFields fields = new() { { "m_fontColor", new Vector4(Stored, 1, 0, Stored) } };
		if (wrapping != "m_enableWordWrapping")
		{
			fields.Add(wrapping, 1);
		}
		game.AddText("Sign", root, "a", game.AddFont("Font", "a"), fields);

		await CheckColor(expected);
	}

	/// <remarks>
	/// In a project made with Unity 6, the text (255, 200, 60) has (255, 147, 11) in its letters and (255, 200, 60) in the line below them.
	/// </remarks>
	[Test]
	public async Task TheLineBelowATextOfTheNewPackageIsBrighterThanItsLetters()
	{
		game.AddText("Sign", root, "<u>a</u>", game.AddFont("Font", "a_"), new() { { "m_fontColor", new Vector4(Stored, 1, 0, 1) }, { "m_TextWrappingMode", 1 } });

		ViewerSceneBuilder.Build("Level", false, [root], []).Meshes[0].TryRead(out MeshData data);

		using (Assert.Multiple())
		{
			await Assert.That(data.Colors!.Length).IsEqualTo(16);
			await Assert.That(data.Colors[0].R).IsEqualTo(Stored).Within(0.001f);
			await Assert.That(data.Colors[4].R).IsEqualTo(Brighter).Within(0.001f);
		}
	}

	[Test]
	public async Task ATextOnACanvasHasItsOwnColor()
	{
		ITransform canvas = game.Game.CreateRect("Canvas", root, default, new Vector2(200, 50));
		game.Game.AddCanvas(canvas, RenderMode_2.World);
		game.AddCanvasText("Sign", canvas, "a", game.AddFont("Font", "a"), new() { { "m_fontColor", new Vector4(Stored, 1, 0, Stored) } });

		await CheckColor(Stored);
	}

	[Test]
	public async Task ATextMeshIsBrighterToo()
	{
		AddTextMesh("a").Color!.Rgba = 0x3300FF33;

		await CheckColor(Brighter);
	}

	[Test]
	public async Task LettersOfAFontFileGetAPicture()
	{
		AddTextMesh("aba");

		ViewerScene scene = ViewerSceneBuilder.Build("Level", false, [root], []);
		scene.Meshes[0].TryRead(out MeshData data);
		LetterPicture? picture = scene.Textures.Single().Letters;

		using (Assert.Multiple())
		{
			await Assert.That(scene.Texts.Single().Problem).IsEqualTo(TextProblem.None);
			await Assert.That(data.Vertices.Length).IsEqualTo(12);
			await Assert.That(data.UV0![0]).IsEqualTo(data.UV0[8]).Because("the same letter has the same place");
			await Assert.That(data.UV0[0]).IsNotEqualTo(data.UV0[4]);
			await Assert.That(picture!.Draw().Max()).IsEqualTo(byte.MaxValue);
		}
	}

	[Test]
	public async Task ALetterThatTheFontFileDoesNotHaveIsMissing()
	{
		AddTextMesh("ax");

		ViewerText text = ViewerSceneBuilder.Build("Level", false, [root], []).Texts.Single();

		await Assert.That((text.Problem, text.MissingLetters)).IsEqualTo((TextProblem.Letters, "x"));
	}

	private async Task CheckColor(float expected)
	{
		ViewerScene scene = ViewerSceneBuilder.Build("Level", false, [root], []);
		scene.Meshes[0].TryRead(out MeshData data);

		using (Assert.Multiple())
		{
			await Assert.That(data.Colors![0].R).IsEqualTo(expected).Within(0.001f);
			await Assert.That(data.Colors[0].G).IsEqualTo(1);
			await Assert.That(data.Colors[0].B).IsEqualTo(0);
			await Assert.That(data.Colors[0].A).IsEqualTo(Stored).Within(0.001f);
		}
	}

	/// <summary>
	/// Adds a <c>TextMesh</c> with a font that has a font file with the letters a and b, and an empty picture.
	/// </summary>
	private ITextMesh AddTextMesh(string value)
	{
		FontFileBuilder file = new();
		file.AddGlyph(FontFileBuilder.Outline(FontFileBuilder.Box(100, 0, 500, 700)), 600, 100, 'a');
		file.AddGlyph(FontFileBuilder.Outline(FontFileBuilder.Box(100, 0, 400, 500)), 500, 100, 'b');
		IFont font = game.Game.Collection.CreateFont();
		font.Name = "Font";
		font.FontSize = 16;
		font.Ascent = 14;
		font.LineSpacing = 18;
		font.FontData = file.Build();
		font.TextureP = game.AddAtlas("Font Texture", 1);

		ITransform transform = game.Game.CreateObject("Sign", root);
		IMeshRenderer renderer = ModelTestGame.AddComponent(transform, ClassIDType.MeshRenderer, game.Game.Collection.CreateMeshRenderer());
		renderer.Enabled = true;
		ITextMesh text = ModelTestGame.AddComponent(transform, ClassIDType.TextMesh, game.Game.Collection.CreateTextMesh());
		text.Text = value;
		text.FontP = font;
		text.FontSize = 20;
		text.CharacterSize = 1;
		text.LineSpacing = 1;
		text.Color!.Rgba = uint.MaxValue;
		return text;
	}
}
