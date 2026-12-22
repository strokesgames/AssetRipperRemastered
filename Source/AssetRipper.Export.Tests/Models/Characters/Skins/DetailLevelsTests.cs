using AssetRipper.Numerics;
using AssetRipper.SourceGenerated;
using AssetRipper.SourceGenerated.Classes.ClassID_137;
using AssetRipper.SourceGenerated.Classes.ClassID_205;
using AssetRipper.SourceGenerated.Classes.ClassID_25;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using AssetRipper.SourceGenerated.Classes.ClassID_43;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Subclasses.LOD;
using System.Numerics;

namespace AssetRipper.Export.Tests.Models.Characters.Skins;

/// <summary>
/// Which level of detail is the best one that a scene file has.
/// </summary>
internal class DetailLevelsTests
{
	/// <summary>
	/// A script can set the mesh of the first level later, or it is made of particles. If such a level hides the others, the file
	/// has nothing of the character.
	/// </summary>
	[Test]
	[Arguments("skinned", "", "Near")]
	[Arguments("skinned", "no mesh", "Far")]
	[Arguments("skinned", "no data", "Far")]
	[Arguments("skinned", "no triangles", "Far")]
	[Arguments("skinned", "triangles without a size", "Far")]
	[Arguments("skinned", "damaged", "Far")]
	[Arguments("rigid", "", "Near")]
	[Arguments("rigid", "no mesh", "Far")]
	[Arguments("rigid", "no data", "Far")]
	[Arguments("rigid", "no triangles", "Far")]
	[Arguments("particles", "", "Far")]
	[Arguments("particles with a mesh", "", "Near")]
	public async Task ALevelCountsOnlyWhenTheFileHasSomethingOfIt(string kind, string flaw, string expected)
	{
		ModelTestGame game = new();
		ITransform root = game.CreateObject("Character");
		ITransform hips = game.CreateObject("Hips", root);
		ITransform near = game.CreateObject("Near", root);
		IRenderer renderer = AddRenderer(game, near, kind, CreateMesh(game, flaw), hips);
		AddLevels(game, root, [renderer], [AddRenderer(game, game.CreateObject("Far", root), "skinned", CreateMesh(game, ""), hips)]);

		SkinTestFile file = SkinTestFile.CreateScene(root);

		await Assert.That(GetMeshNames(file)).IsEqualTo(expected);
	}

	/// <summary>
	/// One mesh of a level is enough to show the character.
	/// </summary>
	[Test]
	[Arguments(true)]
	[Arguments(false)]
	public async Task ALevelNeedsOnlyOneMesh(bool isInFile)
	{
		ModelTestGame game = new();
		ITransform root = game.CreateObject("Character");
		ITransform hips = game.CreateObject("Hips", root);
		IRenderer smoke = AddRenderer(game, game.CreateObject("Smoke", root), "particles", null, hips);
		// A group can also name something that is in no scene at all.
		IRenderer near = AddRenderer(game, game.CreateObject("Near", isInFile ? root : null), "skinned", CreateMesh(game, ""), hips);
		AddLevels(game, root, [smoke, near], [AddRenderer(game, game.CreateObject("Far", root), "skinned", CreateMesh(game, ""), hips)]);

		SkinTestFile file = SkinTestFile.CreateScene(root);

		using (Assert.Multiple())
		{
			await Assert.That(GetMeshNames(file)).IsEqualTo(isInFile ? "Near" : "Far");
			await Assert.That(file.Report).IsEqualTo(isInFile ? "1 skinned mesh is left out because the game shows a more detailed one from close up: Far" : "");
		}
	}

	private static void AddLevels(ModelTestGame game, ITransform transform, params IRenderer[][] levels)
	{
		ILODGroup group = ModelTestGame.AddComponent(transform, ClassIDType.LODGroup, game.Collection.CreateLODGroup());
		group.Enabled = true;
		foreach (IRenderer[] renderers in levels)
		{
			ILOD level = group.LODs.AddNew();
			foreach (IRenderer renderer in renderers)
			{
				level.Renderers.AddNew().Renderer.SetAsset(group.Collection, renderer);
			}
		}
	}

	private static IRenderer AddRenderer(ModelTestGame game, ITransform transform, string kind, IMesh? mesh, ITransform bone)
	{
		if (kind == "skinned")
		{
			ISkinnedMeshRenderer skinned = ModelTestGame.AddComponent(transform, ClassIDType.SkinnedMeshRenderer, game.Collection.CreateSkinnedMeshRenderer());
			skinned.MeshP = mesh;
			skinned.BonesP.Add(bone);
			skinned.Enabled = true;
			return skinned;
		}
		if (kind != "particles")
		{
			ModelTestGame.AddComponent(transform, ClassIDType.MeshFilter, game.Collection.CreateMeshFilter()).MeshP = mesh;
		}
		IRenderer renderer = kind == "rigid"
			? ModelTestGame.AddComponent(transform, ClassIDType.MeshRenderer, game.Collection.CreateMeshRenderer())
			: ModelTestGame.AddComponent(transform, ClassIDType.ParticleSystemRenderer, game.Collection.CreateParticleSystemRenderer());
		renderer.Enabled_C25 = true;
		return renderer;
	}

	private static IMesh? CreateMesh(ModelTestGame game, string flaw)
	{
		MeshData data = SkinTestMesh.CreateSkinned();
		switch (flaw)
		{
			case "no mesh":
				return null;
			case "no data":
				return game.Collection.CreateMesh();
			case "no triangles":
				data = data with { SubMeshes = [] };
				break;
			case "triangles without a size":
				data = data with { Vertices = new Vector3[3] };
				break;
			case "damaged":
				data.ProcessedIndexBuffer[2] = 1000;
				break;
		}
		return game.CreateMesh("Mesh", data);
	}

	private static string GetMeshNames(SkinTestFile file) => string.Join(", ", file.Content.LogicalNodes.Where(node => node.Mesh is not null).Select(node => node.Name));
}
