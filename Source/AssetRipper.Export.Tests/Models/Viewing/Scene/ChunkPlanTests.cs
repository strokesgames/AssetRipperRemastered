using AssetRipper.Export.Modules.Models.Viewing;
using AssetRipper.SourceGenerated.Extensions;
using System.Numerics;

namespace AssetRipper.Export.Tests.Models.Viewing.Scene;

/// <summary>
/// The order in which the browser gets the meshes.
/// </summary>
internal class ChunkPlanTests
{
	private const long Megabyte = 1 << 20;

	[Test]
	public async Task WhatLooksLargeFromTheCameraComesFirst()
	{
		FakeGeometry[] meshes = [new("Small and near", 1, 1), new("Large and far", 1, 10), new("Large and near", 1, 10), new("Around the camera", 1, 500)];
		Vector3[] places = [new(0, 0, 10), new(0, 0, 1000), new(0, 0, 20), default];

		IReadOnlyList<MeshChunk> chunks = Create(meshes, places, _ => true, Vector3.Zero);

		await Assert.That(Describe(meshes, chunks)).IsEqualTo("Around the camera, Large and near, Small and near, Large and far");
	}

	[Test]
	public async Task WithoutACameraLargeThingsComeFirst()
	{
		FakeGeometry[] meshes = [new("Small", 1, 1), new("Large", 1, 10), new("Broken", 1, float.NaN)];

		IReadOnlyList<MeshChunk> chunks = Create(meshes, [default, new(0, 0, 1000), default], _ => true, null);

		await Assert.That(Describe(meshes, chunks)).IsEqualTo("Large, Small, Broken");
	}

	/// <summary>
	/// The first chunk has 2 MB, the others 6 MB, and a mesh that is larger is alone.
	/// </summary>
	[Test]
	public async Task ChunksHaveALimit()
	{
		long[] sizes = [Megabyte, Megabyte, Megabyte, 4 * Megabyte, Megabyte, 50 * Megabyte, 3 * Megabyte];
		FakeGeometry[] meshes = sizes.Select((size, i) => new FakeGeometry(i.ToString(), size, 100 - i)).ToArray();

		IReadOnlyList<MeshChunk> chunks = Create(meshes, new Vector3[meshes.Length], _ => true, null);

		using (Assert.Multiple())
		{
			await Assert.That(Describe(meshes, chunks)).IsEqualTo("0, 1; 2, 3, 4; 5; 6");
			await Assert.That(string.Join(", ", chunks.Select(chunk => chunk.Size / Megabyte))).IsEqualTo("2, 6, 50, 3");
		}
	}

	[Test]
	public async Task WhatTheGameDoesNotShowComesLastAndAlone()
	{
		FakeGeometry[] meshes = [new("Off", 1, 1000), new("On", 1, 1), new("Also off", 1, 2000)];

		IReadOnlyList<MeshChunk> chunks = Create(meshes, new Vector3[3], i => i == 1, Vector3.Zero);

		using (Assert.Multiple())
		{
			await Assert.That(Describe(meshes, chunks)).IsEqualTo("On; Off, Also off");
			await Assert.That(string.Join(", ", chunks.Select(chunk => chunk.IsShown))).IsEqualTo("True, False");
		}
	}

	private static IReadOnlyList<MeshChunk> Create(FakeGeometry[] meshes, Vector3[] places, Func<int, bool> isShown, Vector3? eye)
	{
		RendererGroup[] groups = meshes.Select((_, i) => RendererGroup.Create(new RendererLook(i, default, -1, false), 0, [new RendererInstance(i, i, isShown(i), default, Vector4.One, ViewerInstanceFlags.None)])).ToArray();
		return ChunkPlan.Create(meshes, groups, places.Select(place => ScenePlace.Top with { World = Matrix4x4.CreateTranslation(place) }).ToArray(), eye);
	}

	private static string Describe(FakeGeometry[] meshes, IReadOnlyList<MeshChunk> chunks)
	{
		return string.Join("; ", chunks.Select(chunk => string.Join(", ", chunk.Meshes.Select(mesh => meshes[mesh].Name))));
	}

	private sealed record class FakeGeometry(string Title, long Size, float Radius) : GeometrySource
	{
		public override string Name => Title;

		public override long EstimatedSize => Size;

		public override (Vector3 Center, Vector3 Extent) EstimatedBounds => (default, new Vector3(Radius, 0, 0));

		public override bool TryRead(out MeshData data)
		{
			throw new NotSupportedException("The plan has to do without the vertices.");
		}
	}
}
