using AssetRipper.Export.Modules.Models.Viewing;
using AssetRipper.Export.Modules.Models.Viewing.Texts;
using AssetRipper.Export.Tests.Models.Viewing.Scene;
using AssetRipper.SourceGenerated;
using AssetRipper.SourceGenerated.Classes.ClassID_114;
using AssetRipper.SourceGenerated.Classes.ClassID_225;
using AssetRipper.SourceGenerated.Classes.ClassID_23;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using AssetRipper.SourceGenerated.Enums;
using AssetRipper.SourceGenerated.Extensions;
using System.Numerics;
using System.Text.Json;

namespace AssetRipper.Export.Tests.Models.Viewing.Texts;

/// <summary>
/// The texts of a scene from the components in the files to what the browser gets.
/// </summary>
internal class SceneTextReaderTests
{
	private readonly TextTestGame game = new();
	private readonly ITransform root;
	private readonly IMonoBehaviour font;

	public SceneTextReaderTests()
	{
		root = game.Game.CreateObject("Root");
		font = game.AddFont("Font", "abcdefghij ");
	}

	[Test]
	public async Task ATextIsAMeshOfItsOwn()
	{
		game.AddText("Sign", root, "ab", font);
		game.AddText("Copy", root, "ab", font);

		ViewerScene scene = ViewerSceneBuilder.Build("Level", false, [root], []);
		SceneDescription description = SceneDescription.Read(scene);
		JsonElement material = description.Header.GetProperty("materials")[0];

		using (Assert.Multiple())
		{
			await Assert.That(scene.Meshes.Count).IsEqualTo(2);
			await Assert.That(description.Groups.Length).IsEqualTo(2);
			await Assert.That(description.Header.GetProperty("materials").GetArrayLength()).IsEqualTo(1);
			await Assert.That(material.GetProperty("text").GetProperty("picture").GetString()).IsEqualTo("distance");
			await Assert.That(description.Header.GetProperty("missing").GetArrayLength()).IsEqualTo(0);
			await Assert.That(scene.Texts.Select(text => (text.Object, text.Value, text.Problem, text.IsShown))).IsEquivalentTo([(1, "ab", TextProblem.None, true), (2, "ab", TextProblem.None, true)]);
		}
	}

	/// <remarks>
	/// The rectangle is 20 x 5 units with its object in the middle, and the letters are 10 large, which is one unit in a scene.
	/// </remarks>
	[Test]
	public async Task TheMeshHasPlacesPicturesWeightsAndColors()
	{
		game.AddText("Sign", root, "a<b>b</b>", font, new() { { "m_fontColor", new Vector4(1, 0, 0, 0.5f) } });

		ViewerSceneBuilder.Build("Level", false, [root], []).Meshes[0].TryRead(out MeshData data);

		using (Assert.Multiple())
		{
			await Assert.That(data.Vertices.Length).IsEqualTo(8);
			await Assert.That(data.Normals).IsNull();
			await Assert.That(Vector3.Distance(data.Vertices[0], new Vector3(-10 - 0.04f, 2.5f - 0.9f - 0.09f, 0))).IsLessThan(0.0001f);
			await Assert.That(Vector2.Distance(data.UV0![0], new Vector2(10 - 9, 10 - 9) / 1024)).IsLessThan(0.000001f);
			await Assert.That(Vector2.Distance(data.UV0[2], new Vector2(10 + 40 + 9, 10 + 60 + 9) / 1024)).IsLessThan(0.000001f);
			await Assert.That(data.UV1!.Select(weight => weight.X)).IsEquivalentTo([0f, 0f, 0f, 0f, 1f, 1f, 1f, 1f]);
			await Assert.That(data.Colors![0].R).IsEqualTo(1);
			await Assert.That(data.Colors[0].G).IsEqualTo(0);
			await Assert.That(data.Colors[0].A).IsEqualTo(0.5f);
			await Assert.That(data.ProcessedIndexBuffer).IsEquivalentTo([0u, 1u, 2u, 2u, 3u, 0u, 4u, 5u, 6u, 6u, 7u, 4u]);
			await Assert.That(data.SubMeshes.Length).IsEqualTo(1);
		}
	}

	[Test]
	public async Task LettersOfAnotherFontAreAnotherPart()
	{
		IMonoBehaviour other = game.AddFont("Other", "x");
		IMonoBehaviour both = game.AddFont("Both", "a", new() { { "m_FallbackFontAssetTable", new AssetRipper.Assets.IUnityObjectBase?[] { other } } });
		game.AddText("Sign", root, "axa", both);

		ViewerScene scene = ViewerSceneBuilder.Build("Level", false, [root], []);
		scene.Meshes[0].TryRead(out MeshData data);
		SceneDescription description = SceneDescription.Read(scene);

		using (Assert.Multiple())
		{
			await Assert.That(data.SubMeshes.Select(subMesh => (subMesh.FirstIndex, subMesh.IndexCount))).IsEquivalentTo([(0, 12), (12, 6)]);
			await Assert.That(description.Header.GetProperty("textures").EnumerateArray().Select(texture => texture.GetProperty("name").GetString()!)).IsEquivalentTo(["Both Atlas", "Other Atlas"]);
		}
	}

	[Test]
	public async Task WhatIsNotDrawnIsMissingWithItsReason()
	{
		game.AddText("No letters", root, "xyz", font);
		game.AddText("No font", root, "ab", null);
		game.AddText("No size", root, "ab", font, size: Vector2.Zero);
		game.AddText("Symbol", root, "<sprite=0>", font);
		game.AddText("Backwards", root, "ab", font, new() { { "m_isRightToLeft", true } });
		game.AddText("Nothing", root, "", font);
		game.AddText("Off", root, "xyz", font).GameObject_C4P!.SetIsActive(false);
		ITransform unreadable = game.AddText("No script", root, "ab", font);
		unreadable.GameObject_C4P!.TryGetComponent<IMonoBehaviour>()!.Structure = null;

		SceneDescription description = SceneDescription.Build(root);
		JsonElement missing = description.Header.GetProperty("missing")[0];

		using (Assert.Multiple())
		{
			await Assert.That(missing.GetProperty("kind").GetString()).IsEqualTo("text");
			await Assert.That(missing.GetProperty("objects").EnumerateArray().Select(number => description.Names[number.GetInt32()])).IsEquivalentTo(["No letters", "No font", "No size", "Symbol", "Backwards", "No script"]);
			await Assert.That(missing.GetProperty("reasons").EnumerateArray().Select(reason => reason.GetString()!)).IsEquivalentTo(["letters", "font", "rectangle", "unsupported", "unsupported", "script"]);
			await Assert.That(description.Groups).IsEmpty();
		}
	}

	[Test]
	public async Task ATextWithoutAFontHasTheOneOfTheSettings()
	{
		game.AddSettings(font);
		game.AddText("Sign", root, "ab", null);

		ViewerScene scene = ViewerSceneBuilder.Build("Level", false, [root], []);

		using (Assert.Multiple())
		{
			await Assert.That(scene.Texts[0].Problem).IsEqualTo(TextProblem.None);
			await Assert.That(scene.Texts[0].Font).IsSameReferenceAs(font);
		}
	}

	[Test]
	public async Task ATextThatIsOffIsDrawnButNotShown()
	{
		game.AddText("Off", root, "ab", font).GameObject_C4P!.SetIsActive(false);
		game.AddText("Clear", root, "ab", font, new() { { "m_fontColor", new Vector4(1, 1, 1, 0) } });
		ITransform hidden = game.AddText("Hidden", root, "ab", font);
		hidden.GameObject_C4P!.TryGetComponent<IMeshRenderer>()!.Enabled = false;

		ViewerScene scene = ViewerSceneBuilder.Build("Level", false, [root], []);

		using (Assert.Multiple())
		{
			await Assert.That(scene.Meshes.Count).IsEqualTo(3);
			await Assert.That(scene.Texts.Select(text => text.IsShown)).IsEquivalentTo([false, false, false]);
			await Assert.That(SceneDescription.Read(scene).Groups.Sum(group => group.Shown)).IsEqualTo(0);
		}
	}

	[Test]
	public async Task TextsOnACanvasInTheSceneAreDrawnInItsUnits()
	{
		ITransform canvas = game.Game.CreateRect("Canvas", root, default, new Vector2(400, 300));
		game.Game.AddCanvas(canvas, RenderMode_2.World);
		ITransform group = game.Game.CreateRect("Group", canvas, default, new Vector2(400, 300));
		ICanvasGroup half = ModelTestGame.AddComponent(group, ClassIDType.CanvasGroup, game.Game.Collection.CreateCanvasGroup());
		half.Alpha = 0.5f;
		half.Enabled = 1;
		game.AddCanvasText("Label", group, "ab", font);

		ViewerScene scene = ViewerSceneBuilder.Build("Level", false, [root], []);
		scene.Meshes[0].TryRead(out MeshData data);
		SceneDescription description = SceneDescription.Read(scene);

		using (Assert.Multiple())
		{
			await Assert.That(scene.Texts[0].IsShown).IsTrue();
			await Assert.That(data.Vertices[4].X - data.Vertices[0].X).IsEqualTo(5).Within(0.0001f);
			await Assert.That(description.Colors[0]).IsEqualTo("FFFFFF80");
		}
	}

	[Test]
	public async Task TextsOnTheScreenBelongToTheirCanvas()
	{
		ITransform canvas = game.Game.CreateRect("Canvas", root, default, new Vector2(400, 300));
		game.Game.AddCanvas(canvas, RenderMode_2.Overlay);
		game.AddCanvasText("Label", canvas, "xyz", font);

		ViewerScene scene = ViewerSceneBuilder.Build("Level", false, [root], []);
		JsonElement missing = SceneDescription.Read(scene).Header.GetProperty("missing");

		using (Assert.Multiple())
		{
			await Assert.That(scene.Texts).IsEmpty();
			await Assert.That(missing.GetArrayLength()).IsEqualTo(1);
			await Assert.That(missing[0].GetProperty("kind").GetString()).IsEqualTo("canvas");
		}
	}

	[Test]
	public async Task AComponentThatIsOffShowsNothing()
	{
		game.AddText("Off", root, "ab", font).GameObject_C4P!.TryGetComponent<IMonoBehaviour>()!.Enabled = 0;

		await Assert.That(ViewerSceneBuilder.Build("Level", false, [root], []).Texts[0].IsShown).IsFalse();
	}

	[Test]
	public async Task ASceneHasALimitForItsLetters()
	{
		string text = new('a', TextLimits.LettersPerText);
		for (int i = 0; i <= TextLimits.LettersPerScene / TextLimits.LettersPerText; i++)
		{
			game.AddText("Text", root, text, font, new() { { "m_enableWordWrapping", false } });
		}

		TextProblem[] problems = ViewerSceneBuilder.Build("Level", false, [root], []).Texts.Select(static found => found.Problem).ToArray();

		using (Assert.Multiple())
		{
			await Assert.That(problems[..^1].All(static problem => problem is TextProblem.None)).IsTrue();
			await Assert.That(problems[^1]).IsEqualTo(TextProblem.Limit);
		}
	}

	/// <summary>
	/// Its picture would have other letters at the same places.
	/// </summary>
	[Test]
	public async Task TheMaterialOfAnotherFontDoesNotCount()
	{
		IMonoBehaviour other = game.AddFont("Other", "ab");
		game.AddText("Own", root, "ab", font, new() { { "m_sharedMaterial", game.AddMaterial("Same Picture", (SourceGenerated.Classes.ClassID_28.ITexture2D)new TextFontLibrary(null).Get(font)!.Atlas!) } });
		game.AddText("Wrong", root, "ab", font, new() { { "m_sharedMaterial", new TextFontLibrary(null).Get(other)!.Material } });

		SceneDescription description = SceneDescription.Build(root);

		using (Assert.Multiple())
		{
			await Assert.That(description.Header.GetProperty("materials").EnumerateArray().Select(static material => material.GetProperty("name").GetString()!)).IsEquivalentTo(["Same Picture", "Font Material"]);
			await Assert.That(description.Header.GetProperty("textures").GetArrayLength()).IsEqualTo(1);
		}
	}

	/// <summary>
	/// The own sheet of a text comes before the one of the settings, and other texts do not see it.
	/// </summary>
	[Test]
	public async Task ATextHasTheStylesOfItsOwnSheet()
	{
		game.AddScript("TMP_Settings", "TMP Settings", new() { { "m_defaultFontAsset", font }, { "m_defaultStyleSheet", CreateSheet(("Red", 5, "<color=red>")) } });
		IMonoBehaviour own = CreateSheet(("Red", 5, "<color=blue>"), ("Mine", 6, "<color=green>"));
		game.AddText("Own", root, "<style=Red>a</style><style=Mine>b", font, new() { { "m_StyleSheet", own } });
		game.AddText("Standard", root, "<style=Red>a</style>", font);
		game.AddText("Whole", root, "ab", font, new() { { "m_TextStyleHashCode", 5 } });
		game.AddText("Normal", root, "ab", font, new() { { "m_TextStyleHashCode", -1183493901 } });
		game.AddText("Unknown", root, "ab", font, new() { { "m_TextStyleHashCode", 7 } });

		ViewerScene scene = ViewerSceneBuilder.Build("Level", false, [root], []);
		string[] colors = scene.Meshes.Select(static mesh => mesh.TryRead(out MeshData data) ? string.Join(' ', data.Colors!.Chunk(4).Select(static corners => $"{corners[0].R:0}{corners[0].G:0}{corners[0].B:0}")) : "").ToArray();

		using (Assert.Multiple())
		{
			await Assert.That(colors).IsEquivalentTo(["001 010", "100", "100 100", "111 111"]);
			await Assert.That(scene.Texts[^1].Problem).IsEqualTo(TextProblem.Unsupported).Because("nobody knows what this style does");
		}

		IMonoBehaviour CreateSheet(params (string Name, int Number, string Opening)[] styles)
		{
			return game.AddScript("TMP_StyleSheet", "Sheet", new()
			{
				{ "m_StyleList", styles.Select(static style => new ScriptFields() { { "m_Name", style.Name }, { "m_HashCode", style.Number }, { "m_OpeningDefinition", style.Opening }, { "m_ClosingDefinition", "</color>" } }).ToArray() },
			});
		}
	}

	/// <summary>
	/// Letters that are narrower than their font say would stand at wrong places.
	/// </summary>
	[Test]
	[Arguments("m_characterHorizontalScale", 0.6f, TextProblem.Unsupported)]
	[Arguments("m_characterHorizontalScale", 1f, TextProblem.None)]
	[Arguments("m_characterSpacing", float.NaN, TextProblem.None)]
	public async Task NumbersAreRightOrTheTextIsNotDrawn(string name, float value, TextProblem expected)
	{
		game.AddText("Text", root, "ab", font, new() { { name, value } });

		await Assert.That(ViewerSceneBuilder.Build("Level", false, [root], []).Texts[0].Problem).IsEqualTo(expected);
	}

	/// <summary>
	/// Without a layer of its own, a text stands between the glass of the scene. One sprite somewhere must not change that.
	/// </summary>
	[Test]
	[Arguments(true, "Below 1, Sprite 2, Text 2, Above 3", 2)]
	[Arguments(false, "Below 1, Text 2, Above 3", 2)]
	public async Task TextsWithoutALayerStandBetweenOtherThings(bool hasSprite, string expected, int middle)
	{
		game.Game.AddMesh(root, game.Game.CreateMesh("Wall"), game.Game.CreateMaterial("Paint"));
		game.Game.AddMesh(game.Game.CreateObject("Floor", root), game.Game.CreateMesh("Floor"), game.Game.CreateMaterial("Paint"));
		SetOrder(game.AddText("Below", root, "ab", font), -1);
		if (hasSprite)
		{
			game.Game.AddSprite(game.Game.CreateObject("Sprite", root), game.Game.CreateSprite("Sprite"));
		}
		game.AddText("Text", root, "ab", font);
		SetOrder(game.AddText("Above", root, "ab", font), 1);

		SceneDescription description = SceneDescription.Build(root);
		IEnumerable<string> orders = description.Groups.Where(static group => group.Order > 0).Select(group => $"{description.Names[description.Instances[group.First].Object]} {group.Order}");

		using (Assert.Multiple())
		{
			await Assert.That(string.Join(", ", orders)).IsEqualTo(expected);
			await Assert.That(description.Header.GetProperty("middle").GetInt32()).IsEqualTo(middle);
		}

		static void SetOrder(ITransform text, short order)
		{
			text.GameObject_C4P!.TryGetComponent<IMeshRenderer>()!.SortingOrder = order;
		}
	}

	[Test]
	public async Task TextsAndSpritesCoverEachOtherInTheirOrder()
	{
		game.Game.AddSprite(game.Game.CreateObject("Back", root), game.Game.CreateSprite("Back"), order: 1);
		ITransform text = game.AddText("Text", root, "ab", font);
		text.GameObject_C4P!.TryGetComponent<IMeshRenderer>()!.SortingOrder = 2;
		game.Game.AddSprite(game.Game.CreateObject("Front", root), game.Game.CreateSprite("Front"), order: 3);

		SceneDescription description = SceneDescription.Build(root);

		await Assert.That(description.Groups.Select(group => (description.Names[description.Instances[group.First].Object], group.Order))).IsEquivalentTo([("Back", 1), ("Text", 2), ("Front", 3)]);
	}

	[Test]
	public async Task TheAlignmentOfAnOldVersionCounts()
	{
		game.AddText("New", root, "ab", font, new() { { "m_HorizontalAlignment", 4 } });
		game.AddText("Old", root, "ab", font, new() { { "m_HorizontalAlignment", 1 }, { "m_textAlignment", 0x104 } });

		ViewerScene scene = ViewerSceneBuilder.Build("Level", false, [root], []);
		scene.Meshes[0].TryRead(out MeshData first);
		scene.Meshes[1].TryRead(out MeshData second);

		using (Assert.Multiple())
		{
			await Assert.That(first.Vertices[0].X).IsEqualTo(9 - 0.04f).Within(0.0001f);
			await Assert.That(second.Vertices[0].X).IsEqualTo(first.Vertices[0].X);
		}
	}

	[Test]
	public async Task ASavedObjectSaysThatItsTextsAreMissing()
	{
		game.Game.AddMesh(root, game.Game.CreateMesh("Board"), game.Game.CreateMaterial("Paint"));
		game.AddText("Sign", root, "ab", font);

		ViewerScene scene = ViewerSceneBuilder.Build("Level", false, [root], []);

		using MemoryStream stream = new();
		bool isSaved = ObjectModelWriter.TryWrite(scene, 0, stream, out string? note, out _);
		using MemoryStream wholeStream = new();
		bool isWholeSaved = ObjectModelWriter.TryWriteWhole(scene, 0, wholeStream, out string? wholeNote, out _);

		using (Assert.Multiple())
		{
			await Assert.That(isSaved).IsTrue();
			await Assert.That(note).IsEqualTo("One text was left out.");
			await Assert.That(isWholeSaved).IsTrue();
			await Assert.That(wholeNote).IsEqualTo("The texts are not in this file.");
		}
	}

	/// <summary>
	/// The materials of texts have no pipeline, and many signs would switch the lights of the scene to other rules.
	/// </summary>
	[Test]
	public async Task TextsDoNotChooseThePipeline()
	{
		AssetRipper.SourceGenerated.Classes.ClassID_21.IMaterial paint = game.AddMaterial("Paint", null, "Game/Paint");
		paint.Shader_C21P!.ParsedForm!.SubShaders.AddNew().Tags.Tags.Add("RenderPipeline", "UniversalPipeline");
		game.Game.AddMesh(root, game.Game.CreateMesh("Wall"), paint);
		for (int i = 0; i < 3; i++)
		{
			game.AddText("Sign", root, "ab", game.AddFont("Font " + i, "ab"));
		}

		await Assert.That(SceneDescription.Build(root).Header.GetProperty("pipeline").GetString()).IsEqualTo("urp");
	}
}
