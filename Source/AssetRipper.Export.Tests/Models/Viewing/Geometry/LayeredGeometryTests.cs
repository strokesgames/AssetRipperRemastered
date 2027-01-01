using AssetRipper.Export.Modules.Models.Viewing;
using AssetRipper.Export.Tests.Models.Characters.Skins;
using AssetRipper.SourceGenerated.Classes.ClassID_43;
using AssetRipper.SourceGenerated.Enums;
using AssetRipper.SourceGenerated.Extensions;
using System.Numerics;

namespace AssetRipper.Export.Tests.Models.Viewing.Geometry;

/// <summary>
/// Meshes that say for each triangle which layer of a texture array it has.
/// </summary>
internal class LayeredGeometryTests
{
	[Test]
	public async Task EveryLayerIsAnotherSubmeshBehindTheOnesOfTheMesh()
	{
		IMesh mesh = new ModelTestGame().CreateLayeredMesh([3, 2], [6, 3, 6, 2, 2]);

		GeometryAnswer answer = GeometryAnswer.Write(new LayeredGeometry(new MeshGeometry(mesh), mesh, 0));

		using (Assert.Multiple())
		{
			await Assert.That(DescribeParts(mesh)).IsEqualTo("0:3 = 1, 0:6 = 0 2, 1:2 = 3 4");
			await Assert.That(DescribeTriangles(answer)).IsEqualTo("0 1 2 | 3 4 | 1 | 0 2 | 3 4");
			await Assert.That(answer.Positions.Length).IsEqualTo(15).Because("the vertices are only there once");
		}
	}

	/// <summary>
	/// These numbers cannot come from a game that wants the layer from the mesh, so nobody knows what they mean.
	/// </summary>
	[Test]
	[Arguments(2.5f)]
	[Arguments(float.NaN)]
	[Arguments(float.PositiveInfinity)]
	public async Task ASubmeshWithSomethingElseThanLayersStaysWhole(float number)
	{
		IMesh mesh = new ModelTestGame().CreateLayeredMesh([2, 2], [1, number, 4, 5]);

		await Assert.That(DescribeParts(mesh)).IsEqualTo("1:4 = 2, 1:5 = 3");
	}

	[Test]
	public async Task HugeAndNegativeNumbersAreTheLastAndTheFirstLayer()
	{
		IMesh mesh = new ModelTestGame().CreateLayeredMesh(1e30f, -8, 0, 2047, -1e30f);

		await Assert.That(DescribeParts(mesh)).IsEqualTo("0:0 = 1 2 4, 0:2047 = 0 3");
	}

	[Test]
	public async Task HalfPrecisionIsExactEnough()
	{
		IMesh mesh = new ModelTestGame().CreateLayeredMesh(2.0004f, 1.9996f);

		await Assert.That(DescribeParts(mesh)).IsEqualTo("0:2 = 0 1");
	}

	/// <summary>
	/// The vertex shader gives the number of the first corner to the whole triangle.
	/// </summary>
	[Test]
	public async Task TheFirstCornerDecides()
	{
		IMesh mesh = new ModelTestGame().CreateLayeredMesh(0, 0);
		mesh.SetFirstCoordinate([new(0, 0, 5, 1), new(0, 0, 7, 1), new(0, 0, 7, 1), new(0, 0, 7, 1), new(0, 0, 5, 1), new(0, 0, 5, 1)]);

		await Assert.That(DescribeParts(mesh)).IsEqualTo("0:5 = 0, 0:7 = 1");
	}

	[Test]
	public async Task AMeshWithoutAThirdNumberHasNoLayers()
	{
		ModelTestGame game = new();
		IMesh mesh = game.CreateMesh("Mesh", ModelTestGame.CreateTriangles(new(0, 0, 0), new(0, 1, 0), new(1, 0, 0)) with { UV0 = new Vector2[3] });

		GeometryAnswer answer = GeometryAnswer.Write(new LayeredGeometry(new MeshGeometry(mesh), mesh, 0));

		using (Assert.Multiple())
		{
			await Assert.That(MeshLayers.Read(mesh, 0)).IsEmpty();
			await Assert.That(MeshLayers.Read(mesh, 1)).IsEmpty();
			await Assert.That(MeshLayers.Read(mesh, 8)).IsEmpty();
			await Assert.That(DescribeTriangles(answer)).IsEqualTo("0");
		}
	}

	/// <summary>
	/// The browser does not get them, but they stay in the mesh, so that nobody takes it for a whole one.
	/// </summary>
	[Test]
	public async Task IndicesOutsideOfTheVerticesAreNotDrawn()
	{
		ModelTestGame game = new();
		IMesh mesh = game.CreateLayeredMesh(3, 4, 5);
		mesh.SetIndices(0, 1, 2, 3, 4, 900, 6, 7, 8);

		using (Assert.Multiple())
		{
			await Assert.That(DescribeParts(mesh)).IsEqualTo("0:3 = 0 1, 0:5 = 2");
			await Assert.That(DescribeTriangles(GeometryAnswer.Write(new LayeredGeometry(new MeshGeometry(mesh), mesh, 0)))).IsEqualTo("0 2 | 0 | 2");
		}
	}

	[Test]
	public async Task ASubmeshWithoutAnyRealTriangleHasNoLayers()
	{
		IMesh mesh = new ModelTestGame().CreateLayeredMesh(3);
		mesh.SetIndices(0, 1, 900);

		await Assert.That(MeshLayers.Read(mesh, 0)).IsEmpty();
	}

	[Test]
	public async Task ACutMeshIsAProblemAndNotAnEndlessLoop()
	{
		IMesh mesh = new ModelTestGame().CreateLayeredMesh(3, 4);
		mesh.VertexData.Data = mesh.VertexData.Data[..^40];

		// The numbers of the last vertices are gone, so the mesh has no layers.
		await Assert.That(MeshLayers.Read(mesh, 0)).IsEmpty();

		mesh.VertexData.VertexCount = uint.MaxValue / 4;
		await Assert.That(() => MeshLayers.Read(mesh, 0)).Throws<InvalidDataException>();
	}

	/// <summary>
	/// Every submesh of a damaged file can use the same triangles.
	/// </summary>
	[Test]
	public async Task TooManyPartsAreNoParts()
	{
		float[] layers = Enumerable.Range(0, 1000).Select(static i => (float)i).ToArray();
		IMesh mesh = new ModelTestGame().CreateLayeredMesh([1000], layers);
		await Assert.That(MeshLayers.Read(mesh, 0).Count).IsEqualTo(1000);

		for (int i = 0; i < 4; i++)
		{
			mesh.SubMeshes.AddNew().CopyValues(mesh.SubMeshes[0]);
		}

		await Assert.That(MeshLayers.Read(mesh, 0)).IsEmpty();
	}

	/// <summary>
	/// The file is small, but all of its submeshes together have more triangles than anybody can draw.
	/// </summary>
	[Test]
	public async Task SubmeshesWithTheSameTrianglesDoNotNeedEndlessMemory()
	{
		uint[] indices = new uint[6000];
		SubMeshData subMesh = ModelTestGame.CreateTriangles(default, default, default).SubMeshes[0] with { IndexCount = indices.Length };

		using (Assert.Multiple())
		{
			await Assert.That(MeshLayers.Sort(Enumerable.Repeat(subMesh, 100).ToArray(), indices, [1]).Count).IsEqualTo(100);
			await Assert.That(MeshLayers.Sort(Enumerable.Repeat(subMesh, 3000).ToArray(), indices, [1])).IsEmpty();
		}
	}

	[Test]
	public async Task StripsBecomeTrianglesWithTheirFrontOnTheSameSide()
	{
		MeshData data = ModelTestGame.CreateTriangles(new(0, 0, 0), new(0, 1, 0), new(1, 0, 0), new(1, 1, 0));
		uint[] indices = [0, 1, 2, 3];
		IReadOnlyList<MeshLayerPart> parts = MeshLayers.Sort([data.SubMeshes[0] with { IndexCount = 4, Topology = MeshTopology.TriangleStrip }], indices, [1, 1, 1, 1]);

		await Assert.That(parts.Single().Indices.SequenceEqual([0u, 1u, 2u, 2u, 1u, 3u])).IsTrue();
	}

	/// <summary>
	/// The submesh, the layer and the numbers of its triangles for each part.
	/// </summary>
	private static string DescribeParts(IMesh mesh)
	{
		return string.Join(", ", MeshLayers.Read(mesh, 0).Select(static part => $"{part.SubMesh}:{part.Layer} = {DescribeTriangles(part.Indices.Select(static index => (int)index))}"));
	}

	/// <summary>
	/// The numbers of the triangles in each submesh of an answer.
	/// </summary>
	private static string DescribeTriangles(GeometryAnswer answer)
	{
		return string.Join(" | ", answer.Ranges.Chunk(2).Select(range => DescribeTriangles(answer.Indices.Skip(range[0]).Take(range[1]))));
	}

	private static string DescribeTriangles(IEnumerable<int> indices)
	{
		return string.Join(' ', indices.Chunk(3).Select(static corners => corners[0] / 3));
	}
}
