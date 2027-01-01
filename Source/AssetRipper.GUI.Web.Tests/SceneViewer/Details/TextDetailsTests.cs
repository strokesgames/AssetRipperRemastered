using AssetRipper.Export.Modules.Models.Viewing;
using AssetRipper.Export.Modules.Models.Viewing.Texts;
using AssetRipper.GUI.Web.SceneViewer;
using AssetRipper.SourceGenerated;
using AssetRipper.SourceGenerated.Classes.ClassID_1;
using AssetRipper.SourceGenerated.Classes.ClassID_128;
using AssetRipper.SourceGenerated.Classes.ClassID_23;
using AssetRipper.SourceGenerated.Classes.ClassID_25;
using AssetRipper.SourceGenerated.Extensions;
using System.Text.Json;

namespace AssetRipper.GUI.Web.Tests.SceneViewer.Details;

/// <summary>
/// What the answer about one object says about its text.
/// </summary>
internal class TextDetailsTests
{
	[Test]
	public async Task TextIsInTheAnswerAsItIsInTheFile()
	{
		ViewerTestGame game = new();
		IGameObject sign = game.AddToScene("Sign").GameObject_C4P!;
		IFont font = game.Assets.CreateFont();
		font.Name = "Sans";
		ViewerText text = new(0, TextKind.World, "<b>\"Open\"</b>\n\u05d0") { Font = font, Size = 36.5f, IsShown = true };

		JsonElement found = (await ObjectDetailsTests.ReadAsync(game, CreateScene([sign], [text]), 0)).GetProperty("text");

		using (Assert.Multiple())
		{
			await Assert.That(found.GetProperty("value").GetString()).IsEqualTo("<b>\"Open\"</b>\n\u05d0");
			await Assert.That(found.GetProperty("why").ValueKind).IsEqualTo(JsonValueKind.Null);
			await Assert.That(found.GetProperty("letters").GetString()).IsEqualTo("");
			await Assert.That(found.GetProperty("font").GetProperty("name").GetString()).IsEqualTo("Sans");
			await Assert.That(found.GetProperty("size").GetSingle()).IsEqualTo(36.5f);
		}
	}

	[Test]
	public async Task TextWithProblemsHasItsReasonAndNoBrokenNumber()
	{
		ViewerTestGame game = new();
		IGameObject other = game.AddToScene("Other").GameObject_C4P!;
		IGameObject sign = game.AddToScene("Sign").GameObject_C4P!;
		ViewerText hidden = new(1, TextKind.OldWorld, "Closed");
		ViewerText shown = new(1, TextKind.World, new string('x', TextDetailsWriter.MaxText + 1))
		{
			IsShown = true,
			Problem = TextProblem.Letters,
			MissingLetters = "\u00e9\u20ac",
			Size = float.NaN,
		};
		ViewerScene scene = CreateScene([other, sign], [hidden, shown]);

		JsonElement found = (await ObjectDetailsTests.ReadAsync(game, scene, 1)).GetProperty("text");

		using (Assert.Multiple())
		{
			await Assert.That((await ObjectDetailsTests.ReadAsync(game, scene, 0)).GetProperty("text").ValueKind).IsEqualTo(JsonValueKind.Null);
			await Assert.That(found.GetProperty("value").GetString()!.Length).IsEqualTo(TextDetailsWriter.MaxText).Because("the text that the game shows counts, and it is cut");
			await Assert.That(found.GetProperty("why").GetString()).IsEqualTo("letters");
			await Assert.That(found.GetProperty("letters").GetString()).IsEqualTo("\u00e9\u20ac");
			await Assert.That(found.GetProperty("font").ValueKind).IsEqualTo(JsonValueKind.Null);
			await Assert.That(found.GetProperty("size").GetSingle()).IsEqualTo(0f);
		}
	}

	/// <summary>
	/// A text on a canvas has no renderer, but it can be in the picture.
	/// </summary>
	[Test]
	[Arguments(TextProblem.None, true, false, null)]
	[Arguments(TextProblem.None, false, false, "renderer")]
	[Arguments(TextProblem.Font, true, false, "text")]
	[Arguments(TextProblem.Font, false, false, "text")]
	[Arguments(TextProblem.Font, true, true, null)]
	public async Task ObjectWithATextIsNotNothing(TextProblem problem, bool isShown, bool hasMesh, string? expected)
	{
		ViewerTestGame game = new();
		IGameObject sign = game.AddToScene("Sign").GameObject_C4P!;
		IRenderer renderer = ViewerTestGame.AddComponent(game.AddToScene("Pole"), ClassIDType.MeshRenderer, game.SceneAssets.CreateMeshRenderer());
		renderer.Enabled_C25 = true;
		IGameObject pole = renderer.GameObject_C2P!;
		IGameObject shown = hasMesh ? pole : sign;

		ViewerScene scene = CreateScene([shown], [new ViewerText(0, TextKind.Canvas, "Open") { Problem = problem, IsShown = isShown }], [renderer]);

		await Assert.That(ObjectVisibility.FindReason(scene, 0)).IsEqualTo(expected);
	}

	[Test]
	public async Task EveryReasonHasASentence()
	{
		using JsonDocument texts = JsonDocument.Parse(SceneViewerTexts.ToJson());

		using (Assert.Multiple())
		{
			foreach (TextProblem problem in Enum.GetValues<TextProblem>().Where(static problem => problem is not TextProblem.None))
			{
				string name = $"text_{TextProblems.GetName(problem)}";
				await Assert.That(texts.RootElement.TryGetProperty(name, out _)).IsTrue().Because(name);
			}
		}
	}

	private static ViewerScene CreateScene(IReadOnlyList<IGameObject> objects, IReadOnlyList<ViewerText> texts, params IEnumerable<IRenderer> drawable)
	{
		return new ViewerScene
		{
			Name = "Level",
			Token = "",
			Objects = objects,
			Parents = [.. objects.Select(static _ => -1)],
			Meshes = [],
			Textures = [],
			Chunks = [],
			Description = [],
			Drawable = drawable.ToHashSet(),
			LowerDetails = new HashSet<IRenderer>(),
			Texts = texts,
		};
	}
}
