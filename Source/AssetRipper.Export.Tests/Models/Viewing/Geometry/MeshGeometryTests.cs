using AssetRipper.Export.Modules.Models.Viewing;
using AssetRipper.Export.Tests.Models.Characters.Skins;
using AssetRipper.SourceGenerated.Classes.ClassID_43;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Subclasses.CompressedMesh;
using AssetRipper.SourceGenerated.Subclasses.PackedBitVector_Int32;
using AssetRipper.SourceGenerated.Subclasses.PackedBitVector_Single;
using System.Numerics;

namespace AssetRipper.Export.Tests.Models.Viewing.Geometry;

/// <summary>
/// Ordinary meshes of a game.
/// </summary>
internal class MeshGeometryTests
{
	[Test]
	public async Task AMeshIsInItsOwnSpaceWithTheTextureRowsOfUnity()
	{
		ModelTestGame game = new();
		MeshData data = ModelTestGame.CreateTriangles(SkinTestMesh.Triangle) with { UV0 = [new(0, 0.25f), new(0, 1), new(1, 0.25f)] };
		IMesh mesh = game.CreateMesh("Mesh", data);

		GeometryAnswer answer = GeometryAnswer.Write(new MeshGeometry(mesh));

		using (Assert.Multiple())
		{
			await Assert.That(answer.Problem).IsNull();
			await Assert.That(answer.Positions.SequenceEqual(SkinTestMesh.Triangle)).IsTrue();
			await Assert.That(answer.UV0!.SequenceEqual(data.UV0)).IsTrue();
			await Assert.That(answer.Indices.SequenceEqual([0, 1, 2])).IsTrue();
		}
	}

	[Test]
	public async Task TheSizeIsKnownWithoutReadingTheVertices()
	{
		ModelTestGame game = new();
		MeshData data = ModelTestGame.CreateTriangles(Enumerable.Repeat(Vector3.One, 3000).ToArray()) with
		{
			Normals = new Vector3[3000],
			UV0 = new Vector2[3000],
			UV1 = new Vector2[3000],
			Colors = new Numerics.ColorFloat[3000],
		};
		MeshGeometry geometry = new(game.CreateMesh("Mesh", data));

		long estimated = geometry.EstimatedSize;

		await Assert.That(estimated).IsBetween(GeometryAnswer.Write(geometry).Bytes.Length - 100, GeometryAnswer.Write(geometry).Bytes.Length + 100);
	}

	/// <summary>
	/// The number of vertices decides how much memory is needed, so it cannot be believed.
	/// </summary>
	[Test]
	public async Task AMeshThatClaimsMoreVerticesThanItsDataIsAProblem()
	{
		ModelTestGame game = new();
		IMesh mesh = game.CreateMesh("Mesh", ModelTestGame.CreateTriangles(SkinTestMesh.Triangle));
		mesh.VertexData.VertexCount = 100_000_000;
		IMesh compressed = game.Collection.CreateMesh();
		compressed.FillWithCompressedMeshData(ModelTestGame.CreateTriangles(SkinTestMesh.Triangle));
		GeometryAnswer good = GeometryAnswer.Write(new MeshGeometry(compressed));
		compressed.CompressedMesh.Vertices.NumItems = 300_000_000;

		using (Assert.Multiple())
		{
			await Assert.That(GeometryAnswer.Write(new MeshGeometry(mesh)).Problem).IsEqualTo("The file has less data than the mesh needs.");
			await Assert.That(good.Positions.Length).IsEqualTo(3);
			await Assert.That(GeometryAnswer.Write(new MeshGeometry(compressed)).Problem).IsEqualTo("The file has less data than the mesh needs.");
		}
	}

	/// <summary>
	/// Each of these fields says how many values it has, and somebody would take that much memory for them.
	/// </summary>
	[Test]
	[Arguments("UV")]
	[Arguments("Normals")]
	[Arguments("Tangents")]
	[Arguments("Weights")]
	[Arguments("NormalSigns")]
	[Arguments("TangentSigns")]
	[Arguments("BoneIndices")]
	[Arguments("FloatColors")]
	public async Task AFieldOfACompressedMeshCannotClaimMoreThanItsData(string field)
	{
		ModelTestGame game = new();
		MeshData data = ModelTestGame.CreateTriangles(SkinTestMesh.Triangle) with
		{
			Normals = [Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ],
			Tangents = [new Vector4(1, 0, 0, 1), new Vector4(0, 1, 0, 1), new Vector4(0, 0, 1, 1)],
			UV0 = [new(0, 0.25f), new(0, 1), new(1, 0.25f)],
		};

		foreach (byte bits in (byte[])[0, 8])
		{
			IMesh mesh = game.Collection.CreateMesh();
			mesh.FillWithCompressedMeshData(data);
			await Assert.That(GeometryAnswer.Write(new MeshGeometry(mesh)).Problem).IsNull();

			Claim(mesh.CompressedMesh, field, bits);
			await Assert.That(GeometryAnswer.Write(new MeshGeometry(mesh)).Problem).IsEqualTo("The file has less data than the mesh needs.").Because($"{bits} bits for each");
		}
	}

	/// <summary>
	/// Says that a field has 100 million values, with 64 bytes for all of them.
	/// </summary>
	private static void Claim(ICompressedMesh mesh, string field, byte bits)
	{
		const uint Count = 100_000_000;
		switch (field)
		{
			case "Weights" or "NormalSigns" or "TangentSigns" or "BoneIndices":
				PackedBitVector_Int32 numbers = field switch
				{
					"Weights" => mesh.Weights,
					"NormalSigns" => mesh.NormalSigns,
					"TangentSigns" => mesh.TangentSigns,
					_ => mesh.BoneIndices,
				};
				(numbers.NumItems, numbers.BitSize, numbers.Data) = (Count, bits, new byte[64]);
				break;
			default:
				PackedBitVector_Single values = field switch
				{
					"UV" => mesh.UV,
					"Normals" => mesh.Normals,
					"Tangents" => mesh.Tangents,
					_ => mesh.FloatColors!,
				};
				(values.NumItems, values.BitSize, values.Data) = (Count, bits, new byte[64]);
				break;
		}
	}

	/// <summary>
	/// An export changes a mesh for a moment while it writes it, and holds this lock.
	/// </summary>
	[Test]
	[Timeout(60_000)]
	public async Task ReadingWaitsForSomebodyWhoChangesTheMesh(CancellationToken cancellationToken)
	{
		ModelTestGame game = new();
		IMesh mesh = game.CreateMesh("Mesh", ModelTestGame.CreateTriangles(SkinTestMesh.Triangle));
		byte[] vertices = mesh.VertexData.Data;
		using ManualResetEventSlim isChanged = new();
		using ManualResetEventSlim isReading = new();
		Thread writer = new(() =>
		{
			lock (mesh)
			{
				mesh.VertexData.Data = [];
				isChanged.Set();
				isReading.Wait(cancellationToken);
				// The reader has the time to get here. Without the lock, it is done long before.
				Thread.Sleep(200);
				mesh.VertexData.Data = vertices;
			}
		});
		writer.Start();
		isChanged.Wait(cancellationToken);

		Task<GeometryAnswer> reader = Task.Run(() =>
		{
			isReading.Set();
			return GeometryAnswer.Write(new MeshGeometry(mesh));
		}, cancellationToken);
		GeometryAnswer answer = await reader;
		writer.Join();

		await Assert.That(answer.Problem).IsNull();
	}

	[Test]
	public async Task OneBrokenMeshDoesNotStopTheNextOne()
	{
		ModelTestGame game = new();
		IMesh mesh = game.CreateMesh("Mesh", ModelTestGame.CreateTriangles(SkinTestMesh.Triangle));
		IMesh failing = FailingMesh.Create(mesh, new InvalidOperationException("The file is damaged."), nameof(IMesh.VertexData));

		using (Assert.Multiple())
		{
			await Assert.That(GeometryAnswer.Write(new MeshGeometry(failing)).Problem).IsEqualTo("The mesh is damaged. The log of the program has the details.").Because("only our own sentences are for a person");
			await Assert.That(GeometryAnswer.Write(new MeshGeometry(mesh)).Problem).IsNull();
		}
	}

	[Test]
	public async Task TheSameMeshIsTheSameSource()
	{
		ModelTestGame game = new();
		MeshData data = ModelTestGame.CreateTriangles(SkinTestMesh.Triangle);
		IMesh mesh = game.CreateMesh("Mesh", data);

		using (Assert.Multiple())
		{
			await Assert.That(new MeshGeometry(mesh)).IsEqualTo(new MeshGeometry(mesh));
			await Assert.That(new MeshGeometry(mesh)).IsNotEqualTo(new MeshGeometry(game.CreateMesh("Mesh", data))).Because("assets compare by reference");
		}
	}
}
