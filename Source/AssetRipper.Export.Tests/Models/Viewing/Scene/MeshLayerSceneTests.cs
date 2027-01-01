using AssetRipper.Export.Modules.Models.Viewing;
using AssetRipper.Export.Tests.Models.Characters.Skins;
using AssetRipper.Export.Tests.Models.Viewing.Geometry;
using AssetRipper.Export.Tests.Models.Viewing.Materials;
using AssetRipper.Export.Tests.Models.Viewing.Model;
using AssetRipper.SourceGenerated.Classes.ClassID_137;
using AssetRipper.SourceGenerated.Classes.ClassID_187;
using AssetRipper.SourceGenerated.Classes.ClassID_23;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using AssetRipper.SourceGenerated.Classes.ClassID_43;
using AssetRipper.SourceGenerated.Enums;
using SharpGLTF.Schema2;
using StbImageNext;
using System.Numerics;
using System.Text.Json;

namespace AssetRipper.Export.Tests.Models.Viewing.Scene;

/// <summary>
/// Combined meshes whose triangles have their pictures in different layers of one texture array.
/// </summary>
internal class MeshLayerSceneTests
{
	[Test]
	public async Task EveryTriangleHasThePictureOfItsOwnLayer()
	{
		ModelTestGame game = new();
		MaterialTestGame wood = new(game.Collection);
		wood.SetAtlas(6, 1);
		ITransform room = game.CreateObject("Room");
		game.AddMesh(room, game.CreateLayeredMesh(6, 3, 3, 2), wood.Material);

		ViewerScene scene = BuildScene(room);

		using (Assert.Multiple())
		{
			await Assert.That(DescribeParts(scene)).IsEqualTo("Room: 0 = layer 2 (3), 1 = layer 3 (1 2), 2 = layer 6 (0)");
			await Assert.That(scene.Textures.Select(texture => texture.Layer).Order()).IsEquivalentTo(new[] { 2, 3, 6 });
		}
	}

	/// <summary>
	/// Most combined meshes only have things from one layer, and it is often not the one of the material.
	/// </summary>
	[Test]
	public async Task AMeshWithOneLayerStaysAsItIs()
	{
		ModelTestGame game = new();
		MaterialTestGame wood = new(game.Collection);
		wood.SetAtlas(6, 1);
		ITransform room = game.CreateObject("Room");
		game.AddMesh(room, game.CreateLayeredMesh(3, 3), wood.Material);

		ViewerScene scene = BuildScene(room);

		using (Assert.Multiple())
		{
			await Assert.That(scene.Meshes.Single()).IsTypeOf<MeshGeometry>();
			await Assert.That(DescribeParts(scene)).IsEqualTo("Room: 0 = layer 3 (0 1)");
		}
	}

	[Test]
	public async Task WithoutTheMeshAsSourceTheMaterialDecides()
	{
		ModelTestGame game = new();
		MaterialTestGame wood = new(game.Collection);
		wood.SetAtlas(6, 0);
		ITransform room = game.CreateObject("Room");
		game.AddMesh(room, game.CreateLayeredMesh(1, 2), wood.Material);

		await Assert.That(DescribeParts(BuildScene(room))).IsEqualTo("Room: 0 = layer 6 (0 1)");
	}

	/// <summary>
	/// Nobody knows what the numbers are, or there are none, so it looks as if the material had the layer.
	/// </summary>
	[Test]
	[Arguments(false)]
	[Arguments(true)]
	public async Task WhatIsNotClearKeepsTheLayerOfTheMaterial(bool isDamaged)
	{
		ModelTestGame game = new();
		MaterialTestGame wood = new(game.Collection);
		wood.SetAtlas(6, 1);
		IMesh mesh = game.CreateLayeredMesh(1, 2.5f);
		if (isDamaged)
		{
			mesh.VertexData.VertexCount = uint.MaxValue / 4;
		}
		ITransform room = game.CreateObject("Room");
		game.AddMesh(room, mesh, wood.Material);

		ViewerScene scene = BuildScene(room);

		SceneDescription description = SceneDescription.Read(scene);
		using (Assert.Multiple())
		{
			await Assert.That(description.Groups.Single().Parts).IsEqualTo("0:0");
			await Assert.That(scene.Textures.Single().Layer).IsEqualTo(6);
		}
	}

	[Test]
	public async Task LayersThatDoNotExistAreTheLastOne()
	{
		ModelTestGame game = new();
		MaterialTestGame wood = new(game.Collection);
		wood.SetAtlas(6, 1);
		ITransform room = game.CreateObject("Room");
		game.AddMesh(room, game.CreateLayeredMesh(1, 7, 9, 2000), wood.Material);

		ViewerScene scene = BuildScene(room);

		using (Assert.Multiple())
		{
			await Assert.That(DescribeParts(scene)).IsEqualTo("Room: 0 = layer 1 (0), 1 = layer 7 (1), 2 = layer 7 (2), 3 = layer 7 (3)");
			await Assert.That(scene.Textures.Count).IsEqualTo(3).Because("the two that exist and the one of the material");
		}
	}

	/// <summary>
	/// The submesh with an ordinary material is drawn in one piece.
	/// </summary>
	[Test]
	public async Task OnlySubmeshesWithSuchAMaterialAreTakenApart()
	{
		ModelTestGame game = new();
		MaterialTestGame wood = new(game.Collection);
		wood.SetAtlas(6, 1);
		MaterialTestGame stone = new(game.Collection);
		stone.SetAtlas(5, 0);
		IMesh mesh = game.CreateLayeredMesh([2, 2], [1, 2, 3, 4]);
		ITransform root = game.CreateObject("Root");
		game.AddMesh(game.CreateObject("Room", root), mesh, wood.Material, stone.Material);
		game.AddMesh(game.CreateObject("Tower", root), mesh, stone.Material, wood.Material);

		ViewerScene scene = BuildScene(root);

		using (Assert.Multiple())
		{
			await Assert.That(DescribeParts(scene)).IsEqualTo("Room: 0 = layer 1 (0), 1 = layer 2 (1), 2 = layer 5 (2 3); Tower: 0 = layer 5 (0 1), 1 = layer 3 (2), 2 = layer 4 (3)");
			await Assert.That(scene.Meshes.Count).IsEqualTo(1).Because("both use the same mesh");
		}
	}

	/// <summary>
	/// In a damaged file, many renderers can use the same mesh, and each layer of each one needs an own material.
	/// </summary>
	[Test]
	[NotInParallel]
	public async Task ASceneCannotHaveAnyNumberOfLayers()
	{
		const int LayerCount = 2048;
		const int RendererCount = 40;
		ModelTestGame game = new();
		IMesh mesh = game.CreateLayeredMesh(Enumerable.Range(0, LayerCount).Select(static i => (float)i).ToArray());
		ITransform root = game.CreateObject("Root");
		for (int i = 0; i < RendererCount; i++)
		{
			MaterialTestGame wood = new(game.Collection);
			wood.SetAtlas(6, 1).Depth = LayerCount;
			game.AddMesh(game.CreateObject("Room", root), mesh, wood.Material);
		}

		ViewerScene? scene = null;
		List<string> log = CapturedLog.Run(() => scene = BuildScene(root));

		int[] partCounts = SceneDescription.Read(scene!).Groups.Select(static group => group.Parts.Split(' ').Length).ToArray();
		using (Assert.Multiple())
		{
			await Assert.That(partCounts.Count(static count => count == LayerCount)).IsEqualTo(32).Because("these are 65,536 parts");
			await Assert.That(partCounts.Count(static count => count == 1)).IsEqualTo(RendererCount - 32);
			await Assert.That(scene!.Textures.Count).IsEqualTo(32 * LayerCount + RendererCount - 32);
			await Assert.That(log.Count(static line => line.StartsWith("Warning: The scene viewer shows some meshes with only one layer", StringComparison.Ordinal))).IsEqualTo(1);
		}
	}

	/// <summary>
	/// They are only described once, so a forest is no problem.
	/// </summary>
	[Test]
	public async Task CopiesOfTheSameThingDoNotCountForTheLimit()
	{
		const int LayerCount = 2048;
		const int RendererCount = 40;
		ModelTestGame game = new();
		MaterialTestGame wood = new(game.Collection);
		wood.SetAtlas(6, 1).Depth = LayerCount;
		IMesh mesh = game.CreateLayeredMesh(Enumerable.Range(0, LayerCount).Select(static i => (float)i).ToArray());
		ITransform root = game.CreateObject("Root");
		for (int i = 0; i < RendererCount; i++)
		{
			game.AddMesh(game.CreateObject("Tree", root), mesh, wood.Material);
		}

		ViewerScene scene = BuildScene(root);

		SceneDescription.Group group = SceneDescription.Read(scene).Groups.Single();
		using (Assert.Multiple())
		{
			await Assert.That(group.Count).IsEqualTo(RendererCount);
			await Assert.That(group.Parts.Split(' ').Length).IsEqualTo(LayerCount);
		}
	}

	[Test]
	public async Task ACharacterHasItsLayersInItsPose()
	{
		ModelTestGame game = new();
		MaterialTestGame wood = new(game.Collection);
		wood.SetAtlas(6, 1);
		ITransform hero = game.CreateObject("Hero", null, new Vector3(5, 0, 0));
		ISkinnedMeshRenderer renderer = game.AddSkinnedMesh(hero, game.CreateLayeredMesh(4, 1));
		renderer.MaterialsP.Add(wood.Material);

		ViewerScene scene = BuildScene(hero);

		using (Assert.Multiple())
		{
			await Assert.That(DescribeParts(scene)).IsEqualTo("Hero: 0 = layer 1 (1), 1 = layer 4 (0)");
			await Assert.That(GeometryAnswer.Write(scene.Meshes.Single()).Positions[0]).IsEqualTo(new Vector3(5, 0, 0));
			await Assert.That(scene.Meshes.Single().PosedRenderer).IsSameReferenceAs(renderer);
		}
	}

	/// <summary>
	/// The file has one material for each layer, and each one has the picture of its layer.
	/// </summary>
	[Test]
	public async Task ASavedObjectHasTheSamePictures()
	{
		ModelTestGame game = new();
		MaterialTestGame wood = new(game.Collection);
		ITexture2DArray array = wood.SetAtlas(6, 1);
		array.Format = (int)GraphicsFormat.R8G8B8A8_SRGB;
		array.ColorSpaceE = ColorSpace.Linear;
		array.Width = 1;
		array.Height = 1;
		array.MipCount = 1;
		array.DataSize = 32;
		array.ImageData = Enumerable.Range(0, 8).SelectMany(static layer => (byte[])[(byte)(10 * layer), 0, 0, 0xFF]).ToArray();
		ITransform room = game.CreateObject("Room");
		game.AddMesh(room, game.CreateLayeredMesh(6, 3, 3, 2), wood.Material);

		SavedObject saved = SavedObject.Save(BuildScene(room), 0);

		IEnumerable<string> parts = saved.Content.LogicalMeshes.Single().Primitives.Select(static primitive =>
		{
			byte[] image = primitive.Material.FindChannel("BaseColor")!.Value.Texture.PrimaryImage.Content.Content.ToArray();
			byte red = ImageResult.FromMemory(image, ColorComponents.RedGreenBlueAlpha).Data[0];
			IEnumerable<float> triangles = primitive.GetVertexAccessor("POSITION").AsVector3Array().Select(static position => position.Z).Distinct().Order();
			return $"{red}: {string.Join(' ', triangles)}";
		});
		await Assert.That(string.Join(", ", parts.Order(StringComparer.Ordinal))).IsEqualTo("20: 3, 30: 1 2, 60: 0");
	}

	/// <summary>
	/// A damaged mesh is not in the file, and that must not depend on the number of its layers.
	/// </summary>
	[Test]
	[Arguments(3)]
	[Arguments(2)]
	public async Task ASavedObjectSaysThatAMeshWithADamagedTriangleIsMissing(int layer)
	{
		ModelTestGame game = new();
		MaterialTestGame wood = new(game.Collection);
		wood.SetAtlas(6, 1);
		ITransform hall = game.CreateObject("Hall");
		game.AddMesh(game.CreateObject("Room", hall), CreateDamagedMesh(game, layer), wood.Material);
		game.AddMesh(game.CreateObject("Chair", hall), game.CreateMesh("Chair", SkinTestMesh.CreateTwoParts()), game.CreateMaterial("Wood"));

		SavedObject saved = SavedObject.Save(BuildScene(hall), 0);

		using (Assert.Multiple())
		{
			await Assert.That(saved.Content.LogicalMeshes.Select(static mesh => mesh.Name)).IsEquivalentTo(new[] { "Chair" });
			await Assert.That(saved.Note!).StartsWith("One mesh could not be read and is missing.");
		}
	}

	/// <summary>
	/// For the viewer it is another mesh when its triangles are sorted by their layers. For a person it is the same one.
	/// </summary>
	[Test]
	public async Task ADamagedMeshCountsOnceWithAndWithoutLayers()
	{
		ModelTestGame game = new();
		MaterialTestGame wood = new(game.Collection);
		wood.SetAtlas(6, 1);
		MaterialTestGame stone = new(game.Collection);
		stone.SetAtlas(5, 0);
		IMesh mesh = CreateDamagedMesh(game, 2);
		ITransform hall = game.CreateObject("Hall");
		game.AddMesh(game.CreateObject("Room", hall), mesh, wood.Material);
		game.AddMesh(game.CreateObject("Tower", hall), mesh, stone.Material);
		game.AddMesh(game.CreateObject("Chair", hall), game.CreateMesh("Chair", SkinTestMesh.CreateTwoParts()), game.CreateMaterial("Wood"));

		ViewerScene scene = BuildScene(hall);

		using (Assert.Multiple())
		{
			await Assert.That(scene.Meshes.Count).IsEqualTo(3);
			await Assert.That(SavedObject.Save(scene, 0).Note!).StartsWith("One mesh could not be read and is missing.");
		}
	}

	[Test]
	public async Task TheBrowserKnowsWhatOnlyHasBakedLight()
	{
		ModelTestGame game = new();
		MaterialTestGame wood = new(game.Collection);
		wood.Shader.ParsedForm!.KeywordNames!.Add("LIGHTMAP_ON");
		MaterialTestGame stone = new(game.Collection);
		ITransform room = game.CreateObject("Room");
		game.AddMesh(room, game.CreateLayeredMesh([1, 1], [0, 0]), wood.Material, stone.Material);

		JsonElement materials = SceneDescription.Build(room).Header.GetProperty("materials");

		await Assert.That(materials.EnumerateArray().Select(static material => material.GetProperty("baked").GetBoolean())).IsEquivalentTo(new[] { true, false });
	}

	/// <summary>
	/// Makes a mesh whose third triangle has a vertex that does not exist.
	/// </summary>
	private static IMesh CreateDamagedMesh(ModelTestGame game, int secondLayer)
	{
		IMesh mesh = game.CreateLayeredMesh(3, secondLayer, 3);
		mesh.SetIndices(0, 1, 2, 3, 4, 5, 6, 7, 900);
		return mesh;
	}

	private static ViewerScene BuildScene(ITransform root)
	{
		return ViewerSceneBuilder.Build("Test", true, [root], []);
	}

	/// <summary>
	/// For each object its parts with the layer of the picture and the numbers of the triangles.
	/// </summary>
	private static string DescribeParts(ViewerScene scene)
	{
		SceneDescription description = SceneDescription.Read(scene);
		return string.Join("; ", description.Groups.Select(group =>
		{
			GeometryAnswer answer = GeometryAnswer.Write(scene.Meshes[group.Mesh]);
			IEnumerable<string> parts = group.Parts.Split(' ').Select((part, i) =>
			{
				int[] numbers = part.Split(':').Select(int.Parse).ToArray();
				int texture = description.Header.GetProperty("materials")[numbers[1]].GetProperty("texture").GetInt32();
				IEnumerable<int> triangles = answer.Indices.Skip(answer.Ranges[2 * numbers[0]]).Take(answer.Ranges[2 * numbers[0] + 1]).Chunk(3).Select(static corners => corners[0] / 3);
				return $"{i} = layer {scene.Textures[texture].Layer} ({string.Join(' ', triangles)})";
			});
			return $"{description.Names[description.Instances[group.First].Object]}: {string.Join(", ", parts)}";
		}));
	}
}
