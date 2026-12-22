using AssetRipper.Export.Configuration;
using AssetRipper.SourceGenerated.Classes.ClassID_23;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using AssetRipper.SourceGenerated.Classes.ClassID_43;
using AssetRipper.SourceGenerated.Extensions;
using SharpGLTF.Schema2;
using System.Numerics;

namespace AssetRipper.Export.Tests.Models;

/// <summary>
/// The place of root objects in the GLB files of scenes and prefabs.
/// </summary>
internal class GlbRootTransformTests
{
	private static readonly Vector3 Position = new(3, 4, 5);
	private static readonly Quaternion Rotation = Quaternion.CreateFromYawPitchRoll(0.5f, 0, 0);
	private static readonly Vector3 Scale = new(2, 2, 2);

	[Test]
	public async Task SceneRootsKeepTheirTransforms()
	{
		ModelTestGame game = new();
		ITransform root = game.CreateObject("House", null, Position, Rotation, Scale);
		game.CreateObject("Door", root, new Vector3(1, 0, 0));
		game.CreateScene("Main");

		ModelRoot model = ModelTestGame.ReadModel(game.Export(), "Main");

		Node house = model.LogicalNodes.Single(node => node.Name == "House");
		Node door = model.LogicalNodes.Single(node => node.Name == "Door");
		using (Assert.Multiple())
		{
			await Assert.That(house.LocalTransform.Translation).IsEqualTo(new Vector3(-3, 4, 5)).Because("the x axis points the other way in glTF");
			await Assert.That(house.LocalTransform.Rotation).IsEqualTo(new Quaternion(Rotation.X, -Rotation.Y, -Rotation.Z, Rotation.W));
			await Assert.That(house.LocalTransform.Scale).IsEqualTo(Scale);
			await Assert.That(door.LocalTransform.Translation).IsEqualTo(new Vector3(-1, 0, 0));
		}
	}

	[Test]
	public async Task StaticBatchedMeshesKeepTheirPlaceInAScene()
	{
		// The vertices of a combined mesh are in world space, and the export moves them back below their object.
		Vector3[] world = [new(10, 0, 0), new(10, 1, 0), new(11, 0, 0)];
		ModelTestGame game = new();
		ITransform root = game.CreateObject("House", null, Position, Rotation, Scale);
		ITransform wall = game.CreateObject("Wall", root, new Vector3(1, 0, 0));
		IMesh mesh = game.CreateMesh("Combined Mesh (root: scene)", ModelTestGame.CreateTriangles(world));
		IMeshRenderer renderer = game.AddMesh(wall, mesh);
		renderer.StaticBatchInfo_C25!.SubMeshCount = 1;
		game.CreateScene("Main");

		ModelRoot model = ModelTestGame.ReadModel(game.Export(), "Main");

		Node node = model.LogicalNodes.Single(node => node.Name == "Wall");
		Vector3[] exported = node.Mesh.Primitives.Single().GetVertexAccessor("POSITION").AsVector3Array()
			.Select(position => Vector3.Transform(position, node.WorldMatrix))
			.OrderBy(position => -position.X + 100 * position.Y)
			.ToArray();
		using (Assert.Multiple())
		{
			await Assert.That(Vector3.Distance(exported[0], new Vector3(-10, 0, 0))).IsLessThan(0.00001f);
			await Assert.That(Vector3.Distance(exported[1], new Vector3(-11, 0, 0))).IsLessThan(0.00001f);
			await Assert.That(Vector3.Distance(exported[2], new Vector3(-10, 1, 0))).IsLessThan(0.00001f);
		}
	}

	[Test]
	public async Task PrefabRootsStayAtTheOrigin()
	{
		ModelTestGame game = new();
		game.CreatePrefab(game.CreateObject("House", null, Position, Rotation, Scale));

		ModelRoot model = ModelTestGame.ReadModel(game.Export(), "House");

		await Assert.That(model.LogicalNodes.Single().LocalTransform.Matrix).IsEqualTo(Matrix4x4.Identity).Because("the place of a prefab means nothing without a scene");
	}

	/// <summary>
	/// Without them, characters of real games come out up to 5.7 times too large. Only the place of a prefab has no meaning.
	/// </summary>
	[Test]
	public async Task PrefabRootsKeepRotationAndScaleWithCharacters()
	{
		ModelTestGame game = new();
		game.CreatePrefab(game.CreateObject("House", null, Position, Rotation, Scale));
		FullConfiguration settings = new();
		settings.ExportSettings.IncludeCharactersInModels = true;

		ModelRoot model = ModelTestGame.ReadModel(game.Export(settings), "House");

		Node house = model.LogicalNodes.Single();
		using (Assert.Multiple())
		{
			await Assert.That(house.LocalTransform.Translation).IsEqualTo(Vector3.Zero);
			await Assert.That(house.LocalTransform.Rotation).IsEqualTo(new Quaternion(Rotation.X, -Rotation.Y, -Rotation.Z, Rotation.W));
			await Assert.That(house.LocalTransform.Scale).IsEqualTo(Scale);
		}
	}
}
