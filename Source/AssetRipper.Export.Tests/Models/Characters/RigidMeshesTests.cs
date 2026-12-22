using AssetRipper.Export.Configuration;
using AssetRipper.SourceGenerated.Classes.ClassID_21;
using AssetRipper.SourceGenerated.Classes.ClassID_23;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using AssetRipper.SourceGenerated.Classes.ClassID_43;
using AssetRipper.SourceGenerated.Extensions;
using SharpGLTF.Schema2;
using System.Numerics;

namespace AssetRipper.Export.Tests.Models.Characters;

/// <summary>
/// Meshes without a skeleton that several objects of a file show.
/// </summary>
internal class RigidMeshesTests
{
	[Test]
	[Arguments(false, "0 1 2 3 4")]
	[Arguments(true, "0 0 1 0 2")]
	public async Task EqualObjectsShareOneMesh(bool includeCharacters, string expected)
	{
		ModelTestGame game = new();
		IMaterial red = CreateMaterial(game, "Red");
		IMaterial blue = CreateMaterial(game, "Blue");
		IMesh chair = CreateMesh(game, "Chair", 1);
		IMesh table = CreateMesh(game, "Table", 2);
		ITransform room = game.CreateObject("Room");
		foreach ((IMesh mesh, IMaterial material) in ((IMesh, IMaterial)[])[(chair, red), (chair, red), (chair, blue), (chair, red), (table, red)])
		{
			game.AddMesh(game.CreateObject(mesh.Name, room), mesh).MaterialsP.Add(material);
		}
		string name = game.CreatePrefab(room).Name;
		FullConfiguration settings = new();
		settings.ExportSettings.IncludeCharactersInModels = includeCharacters;

		ModelRoot file = ModelTestGame.ReadModel(game.Export(settings), name);

		Node[] nodes = file.LogicalNodes.Where(node => node.Mesh is not null).ToArray();
		using (Assert.Multiple())
		{
			await Assert.That(string.Join(' ', nodes.Select(node => node.Mesh.LogicalIndex))).IsEqualTo(expected);
			await Assert.That(string.Join(' ', nodes.Select(node => node.Mesh.Primitives.Single().Material.Name))).IsEqualTo("Red Red Blue Red Red");
			await Assert.That(string.Join(' ', nodes.Select(node => node.Mesh.Primitives.Single().GetVertexAccessor("POSITION").AsVector3Array().Max(position => position.Y)))).IsEqualTo("1 1 1 1 2");
		}
	}

	/// <summary>
	/// SharpGLTF leaves out every triangle that has a tangent without a direction. In one scene of an installed game, that was every
	/// 25th triangle.
	/// </summary>
	[Test]
	[Arguments(false, false)]
	[Arguments(false, true)]
	[Arguments(true, false)]
	[Arguments(true, true)]
	public async Task ATangentWithoutADirectionDoesNotCostTheTriangle(bool isStatic, bool includeCharacters)
	{
		ModelTestGame game = new();
		MeshData data = ModelTestGame.CreateTriangles(new(0, 0, 0), new(0, 1, 0), new(1, 0, 0), new(2, 0, 0), new(2, 1, 0), new(3, 0, 0)) with
		{
			Normals = Enumerable.Repeat(Vector3.UnitZ, 6).ToArray(),
			Tangents = [new(0, 1, 0, 1), new(0, 1, 0, 1), new(0, 1, 0, 1), new(0, 1, 0, 1), default, new(0, 1, 0, 1)],
		};
		ITransform water = game.CreateObject("Water");
		IMeshRenderer renderer = game.AddMesh(water, game.CreateMesh("WaterMesh", data));
		if (isStatic)
		{
			renderer.StaticBatchInfo_C25!.SubMeshCount = 1;
		}
		string name = game.CreatePrefab(water).Name;
		FullConfiguration settings = new();
		settings.ExportSettings.IncludeCharactersInModels = includeCharacters;

		ModelRoot file = ModelTestGame.ReadModel(game.Export(settings), name);

		MeshPrimitive primitive = file.LogicalMeshes.Single().Primitives.Single();
		using (Assert.Multiple())
		{
			await Assert.That(primitive.GetTriangleIndices().Count()).IsEqualTo(2);
			await Assert.That(primitive.GetVertexAccessor("TANGENT").AsVector4Array().Count(tangent => MathF.Abs(tangent.Y) == 1)).IsEqualTo(5).Because("the others keep their direction");
		}
	}

	private static IMaterial CreateMaterial(ModelTestGame game, string name)
	{
		IMaterial result = game.Collection.CreateMaterial();
		result.Name = name;
		return result;
	}

	private static IMesh CreateMesh(ModelTestGame game, string name, float height)
	{
		return game.CreateMesh(name, ModelTestGame.CreateTriangles(new(0, 0, 0), new(0, height, 0), new(1, 0, 0)));
	}
}
