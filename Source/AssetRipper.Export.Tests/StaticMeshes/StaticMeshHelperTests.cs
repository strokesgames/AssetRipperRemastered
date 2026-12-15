using AssetRipper.Assets.Collections;
using AssetRipper.Primitives;
using AssetRipper.Processing.StaticMeshes;
using AssetRipper.SourceGenerated.Classes.ClassID_43;
using AssetRipper.SourceGenerated.Enums;
using AssetRipper.SourceGenerated.Extensions;
using System.Numerics;

namespace AssetRipper.Export.Tests.StaticMeshes;

internal class StaticMeshHelperTests
{
	[Test]
	[Arguments("Rock", "Rock")]
	[Arguments("Rock (1)", "Rock")]
	[Arguments("Rock (12)", "Rock")]
	[Arguments("Rock(Clone)", "Rock")]
	[Arguments("Rock (Clone)", "Rock")]
	[Arguments("Rock(Clone) (3)", "Rock")]
	[Arguments("  Rock  ", "Rock")]
	[Arguments("Cube.001 (1)", "Cube.001")]
	[Arguments("Wall_01", "Wall_01")]
	[Arguments("Splitmesh 5,4,0", "Splitmesh 5,4,0")]
	[Arguments("(1)", "")]
	[Arguments("Säule ★", "Säule ★")]
	public async Task GameObjectNamesAreCleaned(string name, string expected)
	{
		await Assert.That(GameObjectNameCleaner.CleanName(name)).IsEqualTo(expected);
	}

	[Test]
	[Arguments("Combined Mesh (root: scene)", true)]
	[Arguments("Combined Mesh (root: scene) 2", true)]
	[Arguments("Combined Mesh (root: scene) 17", true)]
	[Arguments("Combined Mesh (root: Level Geometry) 3", true)]
	[Arguments("Combined Mesh (root scene)", true)]
	[Arguments("Combined Mesh", false)]
	[Arguments("Cube", false)]
	[Arguments("My Combined Mesh (root: scene)", false)]
	public async Task CombinedMeshesAreRecognizedByName(string name, bool expected)
	{
		IMesh mesh = AssetCreator.CreateCollection(UnityVersion.V_2022).CreateMesh();
		mesh.Name = name;
		await Assert.That(mesh.IsCombinedMesh()).IsEqualTo(expected);
	}

	[Test]
	public async Task MeshMetricsCoverEverySubMesh()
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
		using (Assert.Multiple())
		{
			await Assert.That(mesh.MeshMetrics_0_).IsEqualTo(2.0f).Within(1e-5f);
			await Assert.That(mesh.MeshMetrics_1_).IsEqualTo(2.0f).Within(1e-5f);
		}
	}

	[Test]
	public async Task CompressedMeshHasOneLevelOfDetailOnUnity62()
	{
		IMesh mesh = AssetCreator.CreateCollection(UnityVersion.Parse("6000.2.6f2")).CreateMesh();
		await Assert.That(mesh.Has_MeshLodInfo()).IsTrue();

		mesh.FillWithCompressedMeshData(StaticBatchingSimulator.CreateBoxMesh(subMeshCount: 3));

		using (Assert.Multiple())
		{
			await Assert.That(mesh.MeshLodInfo!.NumLevels).IsEqualTo(1);
			await Assert.That(mesh.MeshLodInfo.SubMeshes).Count().IsEqualTo(3);
			await Assert.That(mesh.MeshLodInfo.SubMeshes.Select(s => s.Levels.Count)).All().Satisfy(count => count.IsEqualTo(1));
		}
	}

	[Test]
	public async Task CompressedMeshBeforeUnity62HasNoLevelsOfDetail()
	{
		IMesh mesh = AssetCreator.CreateCollection(UnityVersion.Parse("6000.0.79f1")).CreateMesh();
		await Assert.That(mesh.Has_MeshLodInfo()).IsFalse();
		await Assert.That(() => mesh.FillWithCompressedMeshData(StaticBatchingSimulator.CreateBoxMesh())).ThrowsNothing();
	}

	[Test]
	public async Task MeshMetricsIgnoreLineSubMeshes()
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

		await Assert.That(() => mesh.FillWithCompressedMeshData(data)).ThrowsNothing();
		await Assert.That(mesh.MeshMetrics_0_).IsEqualTo(4.0f).Within(1e-5f);
	}

	[Test]
	public async Task MeshMetricsIgnoreIncompleteTriangles()
	{
		Vector3[] vertices = [new(0, 0, 0), new(2, 0, 0), new(0, 2, 0)];
		Vector2[] uvs = [new(0, 0), new(1, 0), new(0, 1)];
		uint[] indices = [0, 1, 2, 0];
		SubMeshData[] subMeshes = [new SubMeshData(0, 0, 0, 4, 1, 3, MeshTopology.Triangles, default)];
		MeshData data = new(vertices, null, null, null, uvs, null, null, null, null, null, null, null, null, null, indices, subMeshes);
		IMesh mesh = AssetCreator.CreateCollection(UnityVersion.V_2022).CreateMesh();

		await Assert.That(() => mesh.FillWithCompressedMeshData(data)).ThrowsNothing();
		await Assert.That(mesh.MeshMetrics_0_).IsEqualTo(4.0f).Within(1e-5f);
	}
}
