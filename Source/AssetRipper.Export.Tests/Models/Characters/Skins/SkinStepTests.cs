using AssetRipper.Export.Configuration;
using AssetRipper.Export.Modules.Models;
using AssetRipper.Export.Modules.Models.Characters;
using AssetRipper.Export.Modules.Models.Characters.Skins;
using AssetRipper.SourceGenerated;
using AssetRipper.SourceGenerated.Classes.ClassID_137;
using AssetRipper.SourceGenerated.Classes.ClassID_205;
using AssetRipper.SourceGenerated.Classes.ClassID_21;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using AssetRipper.SourceGenerated.Classes.ClassID_43;
using AssetRipper.SourceGenerated.Extensions;
using SharpGLTF.Schema2;
using System.Numerics;

namespace AssetRipper.Export.Tests.Models.Characters.Skins;

/// <summary>
/// Which skinned renderers get into a GLB file, under which name, and what they share.
/// </summary>
internal class SkinStepTests
{
	[Test]
	[Arguments("renderer")]
	[Arguments("object")]
	[Arguments("parent")]
	public async Task HiddenRenderersStayOutOfScenes(string whatIsOff)
	{
		ITransform root = CreateCharacterWithTwoOutfits(new ModelTestGame(), whatIsOff);

		SkinTestFile file = SkinTestFile.CreateScene(root);

		using (Assert.Multiple())
		{
			await Assert.That(GetMeshNodeNames(file.Content)).IsEqualTo("Shirt");
			await Assert.That(string.Join(' ', file.Model.Renderers.Select(renderer => renderer.Transform.GameObject_C4P!.Name))).IsEqualTo("Shirt");
			await Assert.That(file.Report).IsEqualTo("1 skinned mesh is left out because the game does not show the renderer: Coat");
		}
	}

	[Test]
	[Arguments("renderer")]
	[Arguments("object")]
	[Arguments("parent")]
	public async Task HiddenRenderersAreMarkedInPrefabs(string whatIsOff)
	{
		ITransform root = CreateCharacterWithTwoOutfits(new ModelTestGame(), whatIsOff);

		SkinTestFile file = SkinTestFile.CreatePrefab(root);

		using (Assert.Multiple())
		{
			await Assert.That(GetMeshNodeNames(file.Content)).IsEqualTo("Shirt, Coat (hidden)");
			await Assert.That(string.Join(' ', file.Model.Renderers.Select(renderer => renderer.IsHidden))).IsEqualTo("False True");
			await Assert.That(file.Report).IsEqualTo("1 skinned mesh is marked as hidden because the game does not show the renderer: Coat");
		}
	}

	[Test]
	public async Task AHiddenMeshWithoutASkeletonIsMarkedAsWell()
	{
		ModelTestGame game = new();
		ITransform root = game.CreateObject("Character");
		ITransform face = game.CreateObject("Face", root);
		game.AddSkinnedMesh(face, game.CreateMesh("Face", ModelTestGame.CreateTriangles(SkinTestMesh.Triangle))).Enabled = false;

		SkinTestFile file = SkinTestFile.CreatePrefab(root);

		await Assert.That(string.Join(", ", file.Content.LogicalNodes.Select(node => node.Name))).IsEqualTo("Character, Face (hidden)");
	}

	/// <summary>
	/// Blender calls the object like the mesh when a clip moves the blend shapes.
	/// </summary>
	[Test]
	public async Task AHiddenMeshWithBlendShapesIsMarkedToo()
	{
		ModelTestGame game = new();
		ITransform root = game.CreateObject("Character");
		ITransform hips = game.CreateObject("Hips", root);
		IMesh face = CreateMesh(game, "FaceMesh");
		face.AddBlendShape("Smile", (1, new Vector3(0, 1, 0)));
		IMesh coat = CreateMesh(game, "CoatMesh");
		foreach ((string name, IMesh mesh, bool isEnabled) in ((string, IMesh, bool)[])[("Face", face, true), ("OtherFace", face, false), ("Coat", coat, true), ("OtherCoat", coat, false)])
		{
			game.AddSkinnedMesh(game.CreateObject(name, root), mesh, hips).Enabled = isEnabled;
		}

		SkinTestFile file = SkinTestFile.CreatePrefab(root);

		using (Assert.Multiple())
		{
			await Assert.That(file.GetMeshNode("Face").Mesh.Name).IsEqualTo("FaceMesh");
			await Assert.That(file.GetMeshNode("OtherFace (hidden)").Mesh.Name).IsEqualTo("FaceMesh (hidden)");
			await Assert.That(file.GetMeshNode("OtherCoat (hidden)").Mesh).IsSameReferenceAs(file.GetMeshNode("Coat").Mesh);
		}
	}

	/// <summary>
	/// A character often has the same mesh in several levels of detail, and the game shows one at a time.
	/// </summary>
	[Test]
	[Arguments("", true, "Near", "2 skinned meshes are left out because the game shows a more detailed one from close up: Middle, Far")]
	[Arguments("", false, "Near, Middle, Far", "")]
	[Arguments("group is off", true, "Near, Middle, Far", "")]
	[Arguments("group is not active", true, "Near, Middle, Far", "")]
	[Arguments("first mesh is off", true, "Middle", "")]
	[Arguments("first level is empty", true, "Middle", "")]
	[Arguments("same mesh in two levels", true, "Near, Middle", "")]
	public async Task ScenesShowOnlyTheBestLevelOfDetail(string difference, bool isScene, string expected, string expectedReport)
	{
		ModelTestGame game = new();
		ITransform root = game.CreateObject("Character");
		ITransform hips = game.CreateObject("Hips", root);
		ISkinnedMeshRenderer[] renderers = ((string[])["Near", "Middle", "Far"]).Select(name => game.AddSkinnedMesh(game.CreateObject(name, root), CreateMesh(game, name), hips)).ToArray();
		renderers[0].Enabled = difference != "first mesh is off";
		ITransform groupObject = game.CreateObject("Group", root);
		groupObject.GameObject_C4P!.SetIsActive(difference != "group is not active");
		ILODGroup group = ModelTestGame.AddComponent(groupObject, ClassIDType.LODGroup, game.Collection.CreateLODGroup());
		group.Enabled = difference != "group is off";
		foreach (ISkinnedMeshRenderer renderer in renderers)
		{
			group.LODs.AddNew().Renderers.AddNew().Renderer.SetAsset(group.Collection, renderer);
		}
		if (difference == "first level is empty")
		{
			group.LODs[0].Renderers.Clear();
			renderers[0].GameObject_C2P!.SetIsActive(false);
		}
		if (difference == "same mesh in two levels")
		{
			group.LODs[0].Renderers.AddNew().Renderer.SetAsset(group.Collection, renderers[1]);
		}

		SkinTestFile file = isScene ? SkinTestFile.CreateScene(root) : SkinTestFile.CreatePrefab(root);

		using (Assert.Multiple())
		{
			await Assert.That(GetMeshNodeNames(file.Content)).IsEqualTo(expected);
			if (difference.Length == 0)
			{
				await Assert.That(file.Report).IsEqualTo(expectedReport);
			}
		}
	}

	/// <summary>
	/// The whole way from the setting to the file.
	/// </summary>
	[Test]
	public async Task TheSettingAddsTheCharacter()
	{
		ModelTestGame game = new();
		string name = game.CreatePrefab(CreateCharacterWithTwoOutfits(game, "")).Name;

		ModelRoot without = ModelTestGame.ReadModel(game.Export(), name);
		ModelRoot with = ModelTestGame.ReadModel(game.Export(CreateSettings()), name);

		using (Assert.Multiple())
		{
			await Assert.That(without.LogicalSkins.Count).IsEqualTo(0);
			await Assert.That(without.LogicalMeshes.Count).IsEqualTo(0);
			await Assert.That(with.LogicalSkins.Count).IsEqualTo(2);
			await Assert.That(string.Join(' ', with.LogicalMeshes.Select(mesh => mesh.Name))).IsEqualTo("Shirt Coat");
			await Assert.That(GetMeshNodeNames(with)).IsEqualTo("Shirt, Coat");
		}
	}

	/// <summary>
	/// A skinned renderer has its own mesh, and Unity does not show the mesh of a MeshFilter on the same object.
	/// </summary>
	[Test]
	public async Task ALeftoverMeshFilterIsIgnored()
	{
		ModelTestGame game = new();
		ITransform root = game.CreateObject("Character");
		ITransform hips = game.CreateObject("Hips", root);
		ITransform body = game.CreateObject("Body", root);
		ModelTestGame.AddComponent(body, ClassIDType.MeshFilter, game.Collection.CreateMeshFilter()).MeshP = game.CreateMesh("Leftover", ModelTestGame.CreateTriangles(SkinTestMesh.Triangle));
		game.AddSkinnedMesh(body, CreateMesh(game, "Body"), hips);

		SkinTestFile file = SkinTestFile.CreatePrefab(root);

		using (Assert.Multiple())
		{
			await Assert.That(string.Join(' ', file.Content.LogicalMeshes.Select(mesh => mesh.Name))).IsEqualTo("Body");
			await Assert.That(file.Content.LogicalSkins.Count).IsEqualTo(1);
		}
	}

	[Test]
	public async Task EqualRenderersShareOneMesh()
	{
		ModelTestGame game = new();
		IMaterial red = game.Collection.CreateMaterial();
		red.Name = "Red";
		IMesh mesh = CreateMesh(game, "Body");
		mesh.AddBlendShape("Smile", (1, new Vector3(0, 1, 0)));
		ITransform root = game.CreateObject("Crowd");
		for (int i = 0; i < 5; i++)
		{
			ITransform character = game.CreateObject($"Character{i}", root, new Vector3(i, 0, 0));
			ITransform hips = game.CreateObject("Hips", character);
			ISkinnedMeshRenderer renderer = game.AddSkinnedMesh(game.CreateObject($"Body{i}", character), mesh, hips);
			if (i == 3)
			{
				renderer.BlendShapeWeights!.Add(75);
			}
			if (i == 4)
			{
				renderer.MaterialsP.Add(red);
			}
		}

		SkinTestFile file = SkinTestFile.CreatePrefab(root);

		int[] meshes = file.Content.LogicalNodes.Where(node => node.Mesh is not null).Select(node => node.Mesh.LogicalIndex).ToArray();
		using (Assert.Multiple())
		{
			await Assert.That(string.Join(' ', meshes)).IsEqualTo("0 0 0 1 2").Because("sliders and materials belong to the mesh in the file");
			await Assert.That(file.Content.LogicalMeshes[0].MorphWeights[0]).IsEqualTo(0f);
			await Assert.That(file.Content.LogicalMeshes[1].MorphWeights[0]).IsEqualTo(0.75f);
			await Assert.That(file.Content.LogicalMeshes[2].Primitives.Single().Material.Name).IsEqualTo("Red");
			await Assert.That(file.Content.LogicalSkins.Count).IsEqualTo(5).Because("each has its own skeleton");
		}
	}

	/// <summary>
	/// 285 renderers of two installed games have another number of materials than their mesh has parts.
	/// </summary>
	[Test]
	[Arguments(0, "DefaultMaterial DefaultMaterial")]
	[Arguments(1, "Material0 DefaultMaterial")]
	[Arguments(3, "Material0 Material1")]
	public async Task MaterialsMayBeMissingOrLeftOver(int materialCount, string expected)
	{
		ModelTestGame game = new();
		MeshData data = SkinTestMesh.CreateTwoParts() with { Skin = Enumerable.Repeat(SkinTestMesh.Follow(0), 6).ToArray(), BindPose = [Matrix4x4.Identity] };
		ITransform root = game.CreateObject("Character");
		ISkinnedMeshRenderer renderer = game.AddSkinnedMesh(game.CreateObject("Body", root), game.CreateMesh("Body", data), game.CreateObject("Hips", root));
		for (int i = 0; i < materialCount; i++)
		{
			IMaterial material = game.Collection.CreateMaterial();
			material.Name = $"Material{i}";
			renderer.MaterialsP.Add(material);
		}

		SkinTestFile file = SkinTestFile.CreatePrefab(root);

		IEnumerable<string> materials = file.GetMeshNode("Body").Mesh.Primitives.SelectMany(primitive => Enumerable.Repeat(primitive.Material.Name, primitive.GetTriangleIndices().Count()));
		await Assert.That(string.Join(' ', materials)).IsEqualTo(expected);
	}

	[Test]
	public async Task RenderersWithoutAMeshAreReported()
	{
		ModelTestGame game = new();
		ITransform root = game.CreateObject("Character");
		ITransform hips = game.CreateObject("Hips", root);
		game.AddSkinnedMesh(game.CreateObject("Nothing", root), CreateMesh(game, "Nothing"), hips).MeshP = null;
		game.AddSkinnedMesh(game.CreateObject("NoData", root), game.Collection.CreateMesh(), hips);
		game.AddSkinnedMesh(game.CreateObject("NoTriangles", root), game.CreateMesh("NoTriangles", SkinTestMesh.CreateSkinned() with { SubMeshes = [] }), hips);

		SkinTestFile file = SkinTestFile.CreatePrefab(root);

		string[] expected =
		[
			"1 skinned mesh is left out because the renderer has no mesh: Nothing",
			"1 skinned mesh is left out because the mesh has no data: NoData",
			"1 skinned mesh is left out because the mesh has nothing to draw: NoTriangles",
		];
		using (Assert.Multiple())
		{
			await Assert.That(file.Model.Renderers.Count).IsEqualTo(0);
			await Assert.That(file.Content.LogicalMeshes.Count).IsEqualTo(0);
			await Assert.That(file.Report).IsEqualTo(string.Join('\n', expected));
		}
	}

	// This listens to the static logger, so it runs alone.
	[Test]
	[NotInParallel]
	public async Task ADamagedMeshDoesNotLoseTheOthers()
	{
		ModelTestGame game = new();
		ITransform root = game.CreateObject("Character");
		ITransform hips = game.CreateObject("Hips", root);
		MeshData damaged = SkinTestMesh.CreateSkinned();
		damaged.ProcessedIndexBuffer[2] = 1000;
		game.AddSkinnedMesh(game.CreateObject("Damaged", root), game.CreateMesh("Damaged", damaged), hips);
		game.AddSkinnedMesh(game.CreateObject("Body", root), CreateMesh(game, "Body"), hips);
		CharacterModel model = GlbLevelBuilder.BuildCharacterModel([root.GameObject_C4P!], false);

		List<string> log = CapturedLog.Run(() => new SkinStep().AddTo(model));

		using (Assert.Multiple())
		{
			await Assert.That(model.Renderers.Single().Transform.GameObject_C4P!.Name.String).IsEqualTo("Body");
			await Assert.That(string.Join('\n', model.Report.GetLines())).IsEqualTo("1 skinned mesh is left out because of an error: Damaged");
			await Assert.That(string.Join('\n', log)).Contains("Error: The skinned mesh of 'Damaged' could not be converted.");
		}
	}

	/// <summary>
	/// A character with a visible shirt, and a coat that is off in one of several ways.
	/// </summary>
	private static ITransform CreateCharacterWithTwoOutfits(ModelTestGame game, string whatIsOff)
	{
		ITransform root = game.CreateObject("Character");
		ITransform hips = game.CreateObject("Hips", root);
		game.AddSkinnedMesh(game.CreateObject("Shirt", root), CreateMesh(game, "Shirt"), hips);
		ITransform wardrobe = game.CreateObject("Wardrobe", root);
		ITransform coat = game.CreateObject("Coat", wardrobe);
		game.AddSkinnedMesh(coat, CreateMesh(game, "Coat"), hips).Enabled = whatIsOff != "renderer";
		coat.GameObject_C4P!.SetIsActive(whatIsOff != "object");
		wardrobe.GameObject_C4P!.SetIsActive(whatIsOff != "parent");
		return root;
	}

	private static IMesh CreateMesh(ModelTestGame game, string name) => game.CreateMesh(name, SkinTestMesh.CreateSkinned());

	private static string GetMeshNodeNames(ModelRoot file) => string.Join(", ", file.LogicalNodes.Where(node => node.Mesh is not null).Select(node => node.Name));

	private static FullConfiguration CreateSettings()
	{
		FullConfiguration settings = new();
		settings.ExportSettings.IncludeCharactersInModels = true;
		return settings;
	}
}
