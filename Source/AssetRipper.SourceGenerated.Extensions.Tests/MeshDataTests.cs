using AssetRipper.SourceGenerated.Enums;
using AssetRipper.SourceGenerated.Extensions;
using System.Numerics;

namespace AssetRipper.SourceGenerated.Extensions.Tests;

internal class MeshDataTests
{
	[Test]
	public async Task AccessingNullUV2DoesNotThrow()
	{
		MeshData meshData = MeshData.CreateTriangleMesh() with
		{
			UV2 = null
		};
		await Assert.That(() =>
		{
			meshData.TryGetUV2AtIndex(0);
		}).ThrowsNothing();
	}

	[Test]
	public async Task AccessingEmptyUV2DoesNotThrow()
	{
		MeshData meshData = MeshData.CreateTriangleMesh() with
		{
			UV2 = []
		};
		await Assert.That(() =>
		{
			meshData.TryGetUV2AtIndex(0);
		}).ThrowsNothing();
	}

	[Test]
	[Arguments(4u)]
	[Arguments(uint.MaxValue)] // Adding the base vertex wraps around, as if it was -1.
	public async Task MeshMetricIsTheSameWithABaseVertex(uint baseVertex)
	{
		uint[] absoluteIndices = [4, 5, 7, 6];
		uint[] relativeIndices = absoluteIndices.Select(index => unchecked(index - baseVertex)).ToArray();

		float expected = CreateQuad(absoluteIndices, 0).CalculateMeshMetric(0);
		using (Assert.Multiple())
		{
			await Assert.That(CreateQuad(relativeIndices, baseVertex).CalculateMeshMetric(0)).IsEqualTo(expected);
			await Assert.That(expected).IsEqualTo(3).Because("the metric is the average triangle area, 3, divided by the UV area, 1");
		}
	}

	/// <summary>
	/// Creates a mesh whose one submesh is a quad, stored after another quad of a different size.
	/// </summary>
	private static MeshData CreateQuad(uint[] indices, uint baseVertex)
	{
		Vector3[] vertices =
		[
			new(0, 0, 0), new(0, 1, 0), new(1, 0, 0), new(1, 1, 0),
			new(5, 0, 0), new(5, 2, 0), new(8, 0, 0), new(8, 2, 0),
		];
		Vector2[] uv =
		[
			new(0, 0), new(0, 1), new(1, 0), new(1, 1),
			new(0, 0), new(0, 1), new(1, 0), new(1, 1),
		];
		SubMeshData subMesh = new(baseVertex, 0, 4, indices.Length, 2, 4, MeshTopology.Quads, default);
		return MeshData.Empty with
		{
			Vertices = vertices,
			UV0 = uv,
			ProcessedIndexBuffer = indices,
			SubMeshes = [subMesh],
		};
	}
}