using AssetRipper.Export.Modules.Models.Viewing;
using AssetRipper.Export.Modules.Models.Viewing.Texts;
using AssetRipper.Export.Tests.Models.Viewing.Scene;
using AssetRipper.Numerics;
using AssetRipper.SourceGenerated.Classes.ClassID_114;
using AssetRipper.SourceGenerated.Classes.ClassID_128;
using AssetRipper.SourceGenerated.Classes.ClassID_224;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using AssetRipper.SourceGenerated.Enums;
using AssetRipper.SourceGenerated.Extensions;
using System.Numerics;

namespace AssetRipper.Export.Tests.Models.Viewing.Texts;

/// <summary>
/// The component <c>Text</c> with everything around it that changes its letters: its canvas, its layout group, and its shadow and outline.
/// </summary>
internal class OldCanvasTextTests
{
	private readonly TextTestGame game = new();
	private readonly ITransform root;
	private readonly ITransform canvas;
	private readonly IFont font;

	public OldCanvasTextTests()
	{
		root = game.Game.CreateObject("Root");
		canvas = game.Game.CreateRect("Canvas", root, default, new Vector2(400, 300));
		game.Game.AddCanvas(canvas, RenderMode_2.World);
		font = game.AddFontFile("ab");
	}

	/// <summary>
	/// With 2,800 pixels for each unit, the game makes letters with the most pixels that it can, and they are small.
	/// </summary>
	[Test]
	public async Task TheScalerOfTheCanvasSaysHowManyPixelsThereAre()
	{
		ITransform inner = game.Game.CreateRect("Inner", canvas, default, new Vector2(400, 300));
		game.Game.AddCanvas(inner, RenderMode_2.World);
		game.AddOldText("Label", inner, "ab", font);

		float before = Measure();
		game.AddInterfaceScript(inner, "CanvasScaler", new() { { "m_DynamicPixelsPerUnit", 7f } });
		float withInnerScaler = Measure();
		IMonoBehaviour scaler = game.AddInterfaceScript(canvas, "CanvasScaler", new() { { "m_DynamicPixelsPerUnit", 2800f } });
		float withScaler = Measure();
		scaler.Enabled = 0;

		using (Assert.Multiple())
		{
			await Assert.That(before).IsEqualTo(20).Within(0.001f);
			await Assert.That(withInnerScaler).IsEqualTo(20).Within(0.001f).Because("only the one of the outer canvas counts");
			await Assert.That(withScaler).IsEqualTo(500 / 2800f).Within(0.0001f);
			await Assert.That(Measure()).IsEqualTo(20).Within(0.001f).Because("the component is off");
		}

		float Measure()
		{
			ReadScene().Meshes[0].TryRead(out MeshData data);
			return data.Vertices[4].X - data.Vertices[0].X;
		}
	}

	/// <summary>
	/// Each component copies what is there, and the copies are behind it.
	/// </summary>
	[Test]
	public async Task ShadowAndOutlineAreCopiesOfTheLetters()
	{
		ITransform label = game.AddOldText("Label", canvas, "a", font);
		game.AddInterfaceScript(label, "Shadow", CreateEffect(new Vector4(1, 0, 0, 0.5f), 5, -4, true));
		game.AddInterfaceScript(label, "Outline", CreateEffect(new Vector4(0, 0, 1, 1), 2, 1, false));
		game.AddInterfaceScript(label, "Shadow", CreateEffect(Vector4.One, 100, 100, true)).Enabled = 0;

		ReadScene().Meshes[0].TryRead(out MeshData data);
		Vector3 last = data.Vertices[^4];
		(float X, float Y, ColorFloat Color)[] letters = data.Vertices.Chunk(4).Zip(data.Colors!.Chunk(4), (vertices, colors) => (vertices[0].X - last.X, vertices[0].Y - last.Y, colors[0])).ToArray();

		using (Assert.Multiple())
		{
			await Assert.That(letters.Select(letter => (MathF.Round(letter.X, 2), MathF.Round(letter.Y, 2)))).IsEquivalentTo(
			[
				(7f, -3f), (2f, 1f), (7f, -5f), (2f, -1f), (3f, -3f), (-2f, 1f), (3f, -5f), (-2f, -1f), (5f, -4f), (0f, 0f),
			]);
			await Assert.That(letters[..8].All(letter => letter.Color == new ColorFloat(0, 0, 1, 1))).IsTrue();
			await Assert.That(letters[8].Color).IsEqualTo(new ColorFloat(1, 0, 0, 0.5f));
			await Assert.That(letters[9].Color).IsEqualTo(new ColorFloat(1, 1, 1, 1));
		}
	}

	[Test]
	public async Task ManyOutlinesAreTooManyLetters()
	{
		ITransform label = game.AddOldText("Label", canvas, "a", font);
		for (int i = 0; i < 30; i++)
		{
			game.AddInterfaceScript(label, "Outline", CreateEffect(Vector4.One, 1, 1, true));
		}

		await Assert.That(ReadScene().Texts[0].Problem).IsEqualTo(TextProblem.Limit);
	}

	/// <summary>
	/// The game shows nothing for it either, so nothing is missing.
	/// </summary>
	[Test]
	public async Task ATextWithoutAFontIsNotMissing()
	{
		game.AddOldText("Label", canvas, "ab", null);

		ViewerScene scene = ReadScene();

		using (Assert.Multiple())
		{
			await Assert.That(scene.Texts[0].Problem).IsEqualTo(TextProblem.None);
			await Assert.That(scene.Meshes).IsEmpty();
		}
	}

	/// <summary>
	/// The file has 0 for everything that a layout group sets, and then all of its texts would be at the same place.
	/// </summary>
	[Test]
	[Arguments("HorizontalLayoutGroup")]
	[Arguments("VerticalLayoutGroup")]
	[Arguments("GridLayoutGroup")]
	public async Task ALayoutGroupPlacesItsChildrenWhileTheGameRuns(string kind)
	{
		game.AddInterfaceScript(canvas, kind, []);
		ITransform cell = CreateDriven("Cell");
		game.AddOldText("Inside", cell, "ab", font);
		ITransform placed = CreateDriven("Placed");
		((IRectTransform)placed).AnchorMin.SetValues(0, 1);
		((IRectTransform)placed).AnchorMax.SetValues(0, 1);
		game.AddOldText("Saved", placed, "ab", font);
		ITransform ignored = CreateDriven("Ignored");
		game.AddInterfaceScript(ignored, "LayoutElement", new() { { "m_IgnoreLayout", true } });
		game.AddOldText("Free", ignored, "ab", font);

		await Assert.That(ReadScene().Texts.Select(static text => text.Problem)).IsEquivalentTo([TextProblem.Rectangle, TextProblem.None, TextProblem.None]);

		ITransform CreateDriven(string name)
		{
			return game.Game.CreateRect(name, canvas, default, new Vector2(200, 50), Vector2.Zero, Vector2.Zero);
		}
	}

	[Test]
	[Arguments(2, TextProblem.Rectangle)]
	[Arguments(0, TextProblem.None)]
	public async Task ARectangleThatFitsItsTextHasNoSizeInTheFile(int fit, TextProblem expected)
	{
		ITransform label = game.AddOldText("Label", canvas, "ab", font);
		((IRectTransform)label).SizeDelta.SetValues(0, 50);
		game.AddInterfaceScript(label, "ContentSizeFitter", new() { { "m_HorizontalFit", fit }, { "m_VerticalFit", 0 } });

		await Assert.That(ReadScene().Texts[0].Problem).IsEqualTo(expected);
	}

	private ViewerScene ReadScene()
	{
		return ViewerSceneBuilder.Build("Level", false, [root], []);
	}

	private static ScriptFields CreateEffect(Vector4 color, float x, float y, bool keepsAlpha)
	{
		return new()
		{
			{ "m_EffectColor", color },
			{ "m_EffectDistance", new Vector4(x, y, 0, 0) },
			{ "m_UseGraphicAlpha", keepsAlpha },
		};
	}
}
