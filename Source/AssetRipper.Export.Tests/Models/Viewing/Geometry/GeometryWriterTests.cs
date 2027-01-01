using AssetRipper.Export.Modules.Models.Viewing;
using AssetRipper.Numerics;
using AssetRipper.SourceGenerated.Enums;
using AssetRipper.SourceGenerated.Extensions;
using System.Numerics;

namespace AssetRipper.Export.Tests.Models.Viewing.Geometry;

/// <summary>
/// Meshes on their way to the browser, also those of damaged files.
/// </summary>
internal class GeometryWriterTests
{
	/// <summary>
	/// The corners of a square.
	/// </summary>
	private static readonly Vector3[] Square = [new(0, 0, 0), new(0, 2, 0), new(2, 2, 0), new(2, 0, 0)];

	[Test]
	public async Task EverythingThatAMeshHasArrives()
	{
		MeshData data = Create(Square, [0, 1, 2, 0, 2, 3], new SubMeshData(0, 0, 0, 6, 2, 4, MeshTopology.Triangles, default)) with
		{
			Normals = [new(0, 0, -1), new(0, 0, -5), new(0.6f, 0.8f, 0), new(1, 0, 0)],
			UV0 = [new(0, 0.25f), new(0, 1.25f), new(1, 1.25f), new(1, 0.25f)],
			UV1 = [new(0.5f, 0.5f), default, default, default],
			Colors = [new(1, 0, 0, 1), new(0, 2, 0, 0.5f), new(-1, 0, 0, 0), default],
		};

		GeometryAnswer answer = Write(data);

		using (Assert.Multiple())
		{
			await Assert.That(answer.Kind).IsEqualTo(ViewerSection.Mesh);
			await Assert.That(answer.Id).IsEqualTo(7);
			await Assert.That(answer.Positions.SequenceEqual(Square)).IsTrue();
			await Assert.That(answer.Box.SequenceEqual([new(0, 0, 0), new(2, 2, 0)])).IsTrue();
			await Assert.That(string.Join(", ", answer.Normals!)).IsEqualTo("0 0 -127 0, 0 0 -127 0, 76 102 0 0, 127 0 0 0");
			await Assert.That(answer.UV0!.SequenceEqual(data.UV0)).IsTrue().Because("row 0 is the lowest one in Unity and in WebGL");
			await Assert.That(answer.UV1!.SequenceEqual(data.UV1)).IsTrue();
			await Assert.That(string.Join(", ", answer.Colors!)).IsEqualTo("FF0000FF, 00FF0080, 00000000, 00000000");
			await Assert.That(answer.Indices.SequenceEqual([0, 1, 2, 0, 2, 3])).IsTrue();
			await Assert.That(answer.Ranges.SequenceEqual([0, 6])).IsTrue();
			await Assert.That(answer.Densities.SequenceEqual([0.5f])).IsTrue().Because("one repetition of the picture is 2 units long");
		}
	}

	[Test]
	public async Task WhatAMeshDoesNotHaveIsLeftOut()
	{
		GeometryAnswer answer = Write(Create(Square, [0, 1, 2], new SubMeshData(0, 0, 0, 3, 1, 4, MeshTopology.Triangles, default)));

		using (Assert.Multiple())
		{
			await Assert.That(answer.Normals).IsNull();
			await Assert.That(answer.UV0).IsNull();
			await Assert.That(answer.UV1).IsNull();
			await Assert.That(answer.Colors).IsNull();
			await Assert.That(answer.Densities.SequenceEqual([0f])).IsTrue();
		}
	}

	[Test]
	[Arguments(MeshTopology.Triangles, "0 1 2, 1 2 3", new uint[] { 0, 1, 2, 1, 2, 3 })]
	[Arguments(MeshTopology.TriangleStrip, "0 1 2, 2 1 3", new uint[] { 0, 1, 2, 3 })]
	[Arguments(MeshTopology.TriangleStrip, "0 1 2", new uint[] { 0, 1, 2, 2 })]
	[Arguments(MeshTopology.Quads, "0 1 2, 0 2 3", new uint[] { 0, 1, 2, 3 })]
	[Arguments(MeshTopology.Lines, "", new uint[] { 0, 1, 2, 3 })]
	[Arguments(MeshTopology.Points, "", new uint[] { 0, 1, 2, 3 })]
	public async Task EverythingBecomesTriangles(MeshTopology topology, string expected, uint[] indices)
	{
		GeometryAnswer answer = Write(Create(Square, indices, new SubMeshData(0, 0, 0, indices.Length, 0, 4, topology, default)));

		using (Assert.Multiple())
		{
			await Assert.That(answer.Problem).IsNull();
			await Assert.That(DescribeTriangles(answer, 0)).IsEqualTo(expected);
		}
	}

	[Test]
	public async Task TheBaseVertexIsInTheIndices()
	{
		MeshData data = Create([.. Square, .. Square], [0, 1, 2, 0, 1, 2],
			new SubMeshData(0, 0, 0, 3, 1, 4, MeshTopology.Triangles, default),
			new SubMeshData(4, 3, 4, 3, 1, 4, MeshTopology.Triangles, default));

		GeometryAnswer answer = Write(data);

		using (Assert.Multiple())
		{
			await Assert.That(DescribeTriangles(answer, 0)).IsEqualTo("0 1 2");
			await Assert.That(DescribeTriangles(answer, 1)).IsEqualTo("4 5 6");
		}
	}

	[Test]
	[Arguments(65535, false)]
	[Arguments(65536, true)]
	public async Task LargeMeshesHaveWideIndices(int count, bool isWide)
	{
		Vector3[] vertices = Enumerable.Range(0, count).Select(i => new Vector3(i, 0, 0)).ToArray();
		uint last = (uint)count - 1;

		GeometryAnswer answer = Write(Create(vertices, [0, 1, last], new SubMeshData(0, 0, 0, 3, 1, count, MeshTopology.Triangles, default)));

		using (Assert.Multiple())
		{
			await Assert.That(answer.HasWideIndices).IsEqualTo(isWide);
			await Assert.That(answer.Indices.SequenceEqual([0, 1, (int)last])).IsTrue();
			await Assert.That(answer.Positions[^1]).IsEqualTo(vertices[^1]);
		}
	}

	[Test]
	public async Task BrokenNumbersBecomeZero()
	{
		MeshData data = Create([new(float.NaN, 1, 2), new(float.PositiveInfinity, 3, 0), new(1, 1, 1)], [0, 1, 2], new SubMeshData(0, 0, 0, 3, 1, 3, MeshTopology.Triangles, default)) with
		{
			Normals = [new(float.NaN, 0, 0), Vector3.Zero, Vector3.UnitX],
			UV0 = [new(float.NaN, 1), Vector2.One, Vector2.Zero],
		};

		GeometryAnswer answer = Write(data);

		using (Assert.Multiple())
		{
			await Assert.That(answer.Positions.SequenceEqual([new(0, 1, 2), new(0, 3, 0), new(1, 1, 1)])).IsTrue();
			await Assert.That(answer.Box.SequenceEqual([new(0, 1, 0), new(1, 3, 2)])).IsTrue();
			await Assert.That(string.Join(", ", answer.Normals!)).IsEqualTo("0 127 0 0, 0 127 0 0, 127 0 0 0").Because("the browser divides by the length of a normal");
			await Assert.That(answer.UV0![0]).IsEqualTo(new Vector2(0, 1));
			await Assert.That(answer.Densities.All(float.IsFinite)).IsTrue();
		}
	}

	/// <summary>
	/// The numbers in the table of submeshes and in the index buffer do not have to fit each other in a damaged file.
	/// </summary>
	[Test]
	[Arguments("ends in the middle", 3, 6, "0 2 3")]
	[Arguments("has an incomplete triangle", 0, 5, "0 1 2")]
	[Arguments("starts behind the end", 100, 3, "")]
	[Arguments("starts before the beginning", -3, 3, "")]
	[Arguments("has a negative length", 0, -3, "")]
	public async Task OnlyTheTrianglesThatExistAreUsed(string damage, int first, int count, string expected)
	{
		MeshData data = Create(Square, [0, 1, 2, 0, 2, 3],
			new SubMeshData(0, 0, 0, 3, 1, 4, MeshTopology.Triangles, default),
			new SubMeshData(0, first, 0, count, 1, 4, MeshTopology.Triangles, default));

		GeometryAnswer answer = Write(data);

		using (Assert.Multiple())
		{
			await Assert.That(answer.Problem).IsNull().Because(damage);
			await Assert.That(DescribeTriangles(answer, 0)).IsEqualTo("0 1 2");
			await Assert.That(DescribeTriangles(answer, 1)).IsEqualTo(expected);
		}
	}

	[Test]
	public async Task TrianglesWithUnknownVerticesAreLeftOut()
	{
		GeometryAnswer answer = Write(Create(Square, [0, 1, 4, 0, 1, 2, uint.MaxValue, 1, 2], new SubMeshData(0, 0, 0, 9, 3, 4, MeshTopology.Triangles, default)));

		await Assert.That(DescribeTriangles(answer, 0)).IsEqualTo("0 1 2");
	}

	[Test]
	public async Task AMeshWithoutAnyUsableTriangleIsAProblem()
	{
		GeometryAnswer answer = Write(Create(Square, [9, 9, 9], new SubMeshData(0, 0, 0, 3, 1, 4, MeshTopology.Triangles, default)));

		await Assert.That(answer.Problem).IsEqualTo("The triangles of the mesh do not fit its vertices.");
	}

	/// <summary>
	/// Every submesh can name the whole index buffer. Together they would need 12 GB.
	/// </summary>
	[Test]
	public async Task SubmeshesThatShareTheirIndicesDoNotFillTheMemory()
	{
		uint[] indices = new uint[300_000];
		SubMeshData[] subMeshes = Enumerable.Repeat(new SubMeshData(0, 0, 0, indices.Length, 0, 4, MeshTopology.Triangles, default), 10_000).ToArray();

		GeometryAnswer answer = Write(Create(Square, indices, subMeshes));

		await Assert.That(answer.Problem).IsEqualTo("The mesh has too many triangles.");
	}

	[Test]
	public async Task AMeshThatThrowsIsAProblemWithItsNumber()
	{
		GeometryAnswer answer = GeometryAnswer.Write(new Fake("Broken", () => throw new InvalidDataException("It is broken.")), 3);
		GeometryAnswer empty = GeometryAnswer.Write(new Fake("Empty", () => null), 4);

		using (Assert.Multiple())
		{
			await Assert.That(answer.Kind).IsEqualTo(ViewerSection.MeshProblem);
			await Assert.That(answer.Id).IsEqualTo(3);
			await Assert.That(answer.Problem).IsEqualTo("It is broken.");
			await Assert.That(empty.Id).IsEqualTo(4);
			await Assert.That(empty.Problem).IsEqualTo("The vertices of the mesh are not in the files.");
		}
	}

	private static GeometryAnswer Write(MeshData data)
	{
		return GeometryAnswer.Write(new Fake("Mesh", () => data));
	}

	private static MeshData Create(Vector3[] vertices, uint[] indices, params SubMeshData[] subMeshes)
	{
		return ModelTestGame.CreateTriangles(vertices) with { ProcessedIndexBuffer = indices, SubMeshes = subMeshes };
	}

	private static string DescribeTriangles(GeometryAnswer answer, int subMesh)
	{
		return string.Join(", ", answer.Indices.Skip(answer.Ranges[2 * subMesh]).Take(answer.Ranges[2 * subMesh + 1]).Chunk(3).Select(triangle => string.Join(' ', triangle)));
	}

	private sealed record class Fake(string Title, Func<MeshData?> Read) : GeometrySource
	{
		public override string Name => Title;

		public override long EstimatedSize => 0;

		public override (Vector3 Center, Vector3 Extent) EstimatedBounds => default;

		public override bool TryRead(out MeshData data)
		{
			MeshData? result = Read();
			data = result ?? MeshData.Empty;
			return result is not null;
		}
	}
}
