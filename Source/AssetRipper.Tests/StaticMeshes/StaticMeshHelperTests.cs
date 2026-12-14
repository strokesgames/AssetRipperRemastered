using AssetRipper.Assets.Collections;
using AssetRipper.Primitives;
using AssetRipper.Processing.StaticMeshes;
using AssetRipper.SourceGenerated.Classes.ClassID_43;
using AssetRipper.SourceGenerated.Enums;
using AssetRipper.SourceGenerated.Extensions;
using System.Numerics;

namespace AssetRipper.Tests.StaticMeshes;

internal class StaticMeshHelperTests
{
	[TestCase("Rock", "Rock")]
	[TestCase("Rock (1)", "Rock")]
	[TestCase("Rock (12)", "Rock")]
	[TestCase("Rock(Clone)", "Rock")]
	[TestCase("Rock (Clone)", "Rock")]
	[TestCase("Rock(Clone) (3)", "Rock")]
	[TestCase("  Rock  ", "Rock")]
	[TestCase("Cube.001 (1)", "Cube.001")]
	[TestCase("Wall_01", "Wall_01")]
	[TestCase("Splitmesh 5,4,0", "Splitmesh 5,4,0")]
	[TestCase("(1)", "")]
	[TestCase("Säule ★", "Säule ★")]
	public void GameObjectNamesAreCleaned(string name, string expected)
	{
		Assert.That(GameObjectNameCleaner.CleanName(name), Is.EqualTo(expected));
	}

	[TestCase("Combined Mesh (root: scene)", true)]
	[TestCase("Combined Mesh (root: scene) 2", true)]
	[TestCase("Combined Mesh (root: scene) 17", true)]
	[TestCase("Combined Mesh (root: Level Geometry) 3", true)]
	[TestCase("Combined Mesh (root scene)", true)]
	[TestCase("Combined Mesh", false)]
	[TestCase("Cube", false)]
	[TestCase("My Combined Mesh (root: scene)", false)]
	public void CombinedMeshesAreRecognizedByName(string name, bool expected)
	{
		IMesh mesh = AssetCreator.CreateCollection(UnityVersion.V_2022).CreateMesh();
		mesh.Name = name;
		Assert.That(mesh.IsCombinedMesh(), Is.EqualTo(expected));
	}

	[Test]
	public void MeshMetricsCoverEverySubMesh()
	{
		// Submesh 0: vertex area 0.5, UV area 0.5. Submesh 1: vertex area 2, UV area 0.125.
		Vector3[] vertices =
		[
			new(0, 0, 0), new(1, 0, 0), new(0, 1, 0),
			new(0, 0, 0), new(2, 0, 0), new(0, 2, 0),
		];
		Vector2[] uvs =
		[
			new(0, 0), new(1, 0), new(0, 1),
			new(0, 0), new(0.5f, 0), new(0, 0.5f),
		];
		uint[] indices = [0, 1, 2, 3, 4, 5];
		SubMeshData[] subMeshes =
		[
			new SubMeshData(0, 0, 0, 3, 1, 3, MeshTopology.Triangles, default),
			new SubMeshData(0, 3, 3, 3, 1, 3, MeshTopology.Triangles, default),
		];
		MeshData data = new(vertices, null, null, null, uvs, uvs, null, null, null, null, null, null, null, null, indices, subMeshes);
		ProcessedAssetCollection collection = AssetCreator.CreateCollection(UnityVersion.V_2022);
		IMesh mesh = collection.CreateMesh();

		mesh.FillWithCompressedMeshData(data);

		// Average triangle area (2.5 / 2) divided by the total UV area (0.625)
		using (Assert.EnterMultipleScope())
		{
			Assert.That(mesh.MeshMetrics_0_, Is.EqualTo(2.0f).Within(1e-5f));
			Assert.That(mesh.MeshMetrics_1_, Is.EqualTo(2.0f).Within(1e-5f));
		}
	}

	[Test]
	public void CompressedMeshHasOneLevelOfDetailOnUnity62()
	{
		IMesh mesh = AssetCreator.CreateCollection(UnityVersion.Parse("6000.2.6f2")).CreateMesh();
		Assert.That(mesh.Has_MeshLodInfo());

		mesh.FillWithCompressedMeshData(StaticBatchingSimulator.CreateBoxMesh(subMeshCount: 3));

		using (Assert.EnterMultipleScope())
		{
			Assert.That(mesh.MeshLodInfo!.NumLevels, Is.EqualTo(1));
			Assert.That(mesh.MeshLodInfo.SubMeshes, Has.Count.EqualTo(3));
			Assert.That(mesh.MeshLodInfo.SubMeshes.Select(s => s.Levels.Count), Is.All.EqualTo(1));
		}
	}

	[Test]
	public void CompressedMeshBeforeUnity62HasNoLevelsOfDetail()
	{
		IMesh mesh = AssetCreator.CreateCollection(UnityVersion.Parse("6000.0.79f1")).CreateMesh();
		Assert.That(mesh.Has_MeshLodInfo(), Is.False);
		Assert.DoesNotThrow(() => mesh.FillWithCompressedMeshData(StaticBatchingSimulator.CreateBoxMesh()));
	}

	[Test]
	public void MeshMetricsIgnoreLineSubMeshes()
	{
		// The triangle has area 2 and UV area 0.5. The line submesh comes first and must not count as a triangle.
		Vector3[] vertices = [new(0, 0, 0), new(2, 0, 0), new(0, 2, 0)];
		Vector2[] uvs = [new(0, 0), new(1, 0), new(0, 1)];
		uint[] indices = [0, 1, 0, 1, 2];
		SubMeshData[] subMeshes =
		[
			new SubMeshData(0, 0, 0, 2, 0, 2, MeshTopology.Lines, default),
			new SubMeshData(0, 2, 0, 3, 1, 3, MeshTopology.Triangles, default),
		];
		MeshData data = new(vertices, null, null, null, uvs, null, null, null, null, null, null, null, null, null, indices, subMeshes);
		IMesh mesh = AssetCreator.CreateCollection(UnityVersion.V_2022).CreateMesh();

		Assert.DoesNotThrow(() => mesh.FillWithCompressedMeshData(data));
		Assert.That(mesh.MeshMetrics_0_, Is.EqualTo(4.0f).Within(1e-5f));
	}

	[Test]
	public void MeshMetricsIgnoreIncompleteTriangles()
	{
		Vector3[] vertices = [new(0, 0, 0), new(2, 0, 0), new(0, 2, 0)];
		Vector2[] uvs = [new(0, 0), new(1, 0), new(0, 1)];
		uint[] indices = [0, 1, 2, 0];
		SubMeshData[] subMeshes = [new SubMeshData(0, 0, 0, 4, 1, 3, MeshTopology.Triangles, default)];
		MeshData data = new(vertices, null, null, null, uvs, null, null, null, null, null, null, null, null, null, indices, subMeshes);
		IMesh mesh = AssetCreator.CreateCollection(UnityVersion.V_2022).CreateMesh();

		Assert.DoesNotThrow(() => mesh.FillWithCompressedMeshData(data));
		Assert.That(mesh.MeshMetrics_0_, Is.EqualTo(4.0f).Within(1e-5f));
	}
}
