using AssetRipper.Export.Modules.Models.Viewing;
using AssetRipper.SourceGenerated;
using AssetRipper.SourceGenerated.Classes.ClassID_102;
using AssetRipper.SourceGenerated.Classes.ClassID_114;
using AssetRipper.SourceGenerated.Classes.ClassID_115;
using AssetRipper.SourceGenerated.Classes.ClassID_21;
using AssetRipper.SourceGenerated.Classes.ClassID_218;
using AssetRipper.SourceGenerated.Classes.ClassID_23;
using AssetRipper.SourceGenerated.Classes.ClassID_25;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using AssetRipper.SourceGenerated.Classes.ClassID_43;
using AssetRipper.SourceGenerated.Enums;
using AssetRipper.SourceGenerated.Extensions;
using System.Text.Json;

namespace AssetRipper.Export.Tests.Models.Viewing.Scene;

/// <summary>
/// What the page says about things that it does not draw.
/// </summary>
internal class MissingPartsTests
{
	[Test]
	public async Task ThingsThatTheGameShowsAreListed()
	{
		ModelTestGame game = new();
		ITransform root = game.CreateObject("Root");
		ITerrain terrain = ModelTestGame.AddComponent(game.CreateObject("Hills", root), ClassIDType.Terrain, game.Collection.CreateTerrain());
		terrain.Enabled = 1;
		Add(game, root, "Smoke", ClassIDType.ParticleSystemRenderer, game.Collection.CreateParticleSystemRenderer());
		Add(game, root, "Fire", ClassIDType.ParticleSystemRenderer, game.Collection.CreateParticleSystemRenderer());
		Add(game, root, "Rope", ClassIDType.LineRenderer, game.Collection.CreateLineRenderer());
		Add(game, root, "Off", ClassIDType.LineRenderer, game.Collection.CreateLineRenderer()).Enabled_C25 = false;

		SceneDescription description = SceneDescription.Build(root);

		await Assert.That(Describe(description)).IsEqualTo("terrain 1: Hills; particles 2: Smoke, Fire; line 1: Rope");
	}

	/// <summary>
	/// The page would be silent about something that the game shows and that has no kind of its own.
	/// </summary>
	[Test]
	public async Task EverythingElseIsListedWhenItHasSomethingToShow()
	{
		ModelTestGame game = new();
		ITransform root = game.CreateObject("Root");
		IMaterial paint = game.CreateMaterial("Paint");
		Add(game, root, "Bush", ClassIDType.BillboardRenderer, game.Collection.CreateBillboardRenderer());
		Add(game, root, "Hole", ClassIDType.SpriteMask, game.Collection.CreateSpriteMask());
		game.AddMesh(game.CreateObject("Wire", root), CreateLines(MeshTopology.Lines), paint);
		game.AddMesh(game.CreateObject("Stars", root), CreateLines(MeshTopology.Points), paint);
		game.AddMesh(game.CreateObject("Wire without a material", root), CreateLines(MeshTopology.Lines));
		game.AddMesh(game.CreateObject("Chair", root), game.CreateMesh("Chair"), paint);
		game.AddMesh(game.CreateObject("Empty", root), game.Collection.CreateMesh(), paint);
		game.AddSprite(game.CreateObject("No picture", root), null);

		SceneDescription description = SceneDescription.Build(root);

		await Assert.That(Describe(description)).IsEqualTo("mask 1: Hole; other 3: Bush, Wire, Stars");

		IMesh CreateLines(MeshTopology topology)
		{
			MeshData data = ModelTestGame.CreateTriangles(new(0, 0, 0), new(0, 1, 0), new(1, 0, 0), new(1, 1, 0));
			return game.CreateMesh("Lines", data with { SubMeshes = [data.SubMeshes[0] with { Topology = topology }] });
		}
	}

	/// <summary>
	/// The mesh of a text is made while the game runs, so its renderer has none in the file.
	/// </summary>
	[Test]
	public async Task TextsAreListed()
	{
		ModelTestGame game = new();
		ITransform root = game.CreateObject("Root");
		ITransform old = game.CreateObject("Old", root);
		ITextMesh mesh = ModelTestGame.AddComponent(old, ClassIDType.TextMesh, game.Collection.CreateTextMesh());
		mesh.Text = "Hello";
		mesh.Color!.Rgba = uint.MaxValue;
		AddRenderer(old);
		ITransform modern = game.CreateObject("New", root);
		IMonoScript script = game.Collection.CreateMonoScript();
		script.Namespace = "TMPro";
		script.ClassName_R = "TextMeshPro";
		IMonoBehaviour behaviour = ModelTestGame.AddComponent(modern, ClassIDType.MonoBehaviour, game.Collection.CreateMonoBehaviour());
		behaviour.ScriptP = script;
		behaviour.Enabled = 1;
		AddRenderer(modern);
		AddRenderer(game.CreateObject("Nothing", root));

		SceneDescription description = SceneDescription.Build(root);

		await Assert.That(Describe(description)).IsEqualTo("text 2: Old, New");

		void AddRenderer(ITransform transform)
		{
			IMeshRenderer renderer = ModelTestGame.AddComponent(transform, ClassIDType.MeshRenderer, game.Collection.CreateMeshRenderer());
			renderer.Enabled = true;
		}
	}

	[Test]
	public async Task TheCountIsRightWhenTheListIsCut()
	{
		ModelTestGame game = new();
		ITransform root = game.CreateObject("Root");
		for (int i = 0; i < 250; i++)
		{
			Add(game, root, "Smoke", ClassIDType.ParticleSystemRenderer, game.Collection.CreateParticleSystemRenderer());
		}

		JsonElement missing = SceneDescription.Build(root).Header.GetProperty("missing")[0];

		using (Assert.Multiple())
		{
			await Assert.That(missing.GetProperty("count").GetInt32()).IsEqualTo(250);
			await Assert.That(missing.GetProperty("objects").GetArrayLength()).IsEqualTo(200);
		}
	}

	private static T Add<T>(ModelTestGame game, ITransform root, string name, ClassIDType classID, T renderer) where T : IRenderer
	{
		ModelTestGame.AddComponent(game.CreateObject(name, root), classID, renderer);
		renderer.Enabled_C25 = true;
		return renderer;
	}

	private static string Describe(SceneDescription description)
	{
		return string.Join("; ", description.Header.GetProperty("missing").EnumerateArray().Select(part =>
			$"{part.GetProperty("kind").GetString()} {part.GetProperty("count").GetInt32()}: {string.Join(", ", part.GetProperty("objects").EnumerateArray().Select(index => description.Names[index.GetInt32()]))}"));
	}
}
