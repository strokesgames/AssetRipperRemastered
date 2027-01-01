using AssetRipper.Assets.Collections;
using AssetRipper.Export.UnityProjects.Textures;
using AssetRipper.Import.Skipping;
using AssetRipper.Numerics;
using AssetRipper.Primitives;
using AssetRipper.SourceGenerated.Classes.ClassID_213;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Subclasses.ChannelInfo;
using AssetRipper.SourceGenerated.Subclasses.SpriteMetaData;
using AssetRipper.SourceGenerated.Subclasses.SubMesh;
using System.Numerics;

namespace AssetRipper.Export.Tests.Skipping;

/// <summary>
/// The outline of a sprite is made from its triangles, which can be damaged.
/// </summary>
internal class SpriteShapeTests
{
	/// <summary>
	/// Following the sides of these triangles, or the triangles around a vertex, never came to an end.
	/// </summary>
	/// <param name="triangles">Three vertices for each triangle.</param>
	/// <param name="hasOutline">Whether there is a way around them.</param>
	[Test]
	[Arguments("213 102 024 124 314", true)]
	[Arguments("223 314 041 342 414 432 323", false)]
	[Arguments("221 124 102 552 012 013", true)]
	public async Task TrianglesAreNotFollowedForever(string triangles, bool hasOutline)
	{
		Vector3i[] indices = triangles.Split(' ').Select(triangle => new Vector3i(triangle[0] - '0', triangle[1] - '0', triangle[2] - '0')).ToArray();
		MeshOutlineGenerator generator = new(new Vector3[6], indices);

		// A thread that does not end must not keep the test from failing.
		Task<bool> task = Task.Factory.StartNew(() => TryGenerate(generator), TaskCreationOptions.LongRunning);

		await Assert.That(await task.WaitAsync(TimeSpan.FromSeconds(60))).IsEqualTo(hasOutline);
	}

	/// <summary>
	/// About one of 150 of these sets has no end without a limit.
	/// </summary>
	[Test]
	public async Task RandomTrianglesAreNotFollowedForever()
	{
		const int Count = 20_000;

		Task<int> task = Task.Factory.StartNew(() =>
		{
			int finished = 0;
			for (int seed = 0; seed < Count; seed++)
			{
				Random random = new(seed);
				int vertexCount = random.Next(3, 9);
				Vector3i[] triangles = new Vector3i[random.Next(1, 9)];
				for (int i = 0; i < triangles.Length; i++)
				{
					triangles[i] = new Vector3i(random.Next(vertexCount), random.Next(vertexCount), random.Next(vertexCount));
				}
				TryGenerate(new MeshOutlineGenerator(new Vector3[vertexCount], triangles));
				finished++;
			}
			return finished;
		}, TaskCreationOptions.LongRunning);

		await Assert.That(await task.WaitAsync(TimeSpan.FromSeconds(120))).IsEqualTo(Count);
	}

	[Test]
	public async Task OutlineOfAnIntactSpriteGoesAroundIt()
	{
		Vector3[] vertices = [new(0, 0, 0), new(0, 1, 0), new(1, 1, 0), new(1, 0, 0), new(0.5f, 0.5f, 0)];
		Vector3i[] triangles = [new(4, 0, 1), new(4, 1, 2), new(4, 2, 3), new(4, 3, 0)];

		List<Vector2[]> outlines = new MeshOutlineGenerator(vertices, triangles).GenerateOutlines();

		using (Assert.Multiple())
		{
			await Assert.That(outlines).Count().IsEqualTo(1);
			await Assert.That(outlines[0].OrderBy(point => 2 * point.X + point.Y)).IsEquivalentTo(new Vector2[] { new(0, 0), new(0, 1), new(1, 0), new(1, 1) });
		}
	}

	/// <summary>
	/// There is not enough memory for an array with as many elements as the damaged mesh has vertices or triangles. The exception for that
	/// looks like the memory is full, which has to end the export.
	/// </summary>
	[Test]
	[Arguments(int.MaxValue, 3, "There is not enough data for 2147483647 vertices.")]
	[Arguments(3, int.MaxValue, "There is not enough data for 2147483647 indices.")]
	[Arguments(3, 6, "There is not enough data for 6 indices.")]
	public async Task SpriteWithADamagedMeshKeepsItsPlaceInTheTexture(int vertexCount, int indexCount, string reason)
	{
		ProcessedAssetCollection collection = AssetCreator.CreateCollection(UnityVersion.V_2022);
		ISprite sprite = collection.CreateSprite();
		sprite.Name = "Hat";
		sprite.Rect.Width = 32;
		sprite.Rect.Height = 8;
		sprite.RD.TextureRect.X = 16;
		sprite.RD.TextureRect.Width = 32;
		sprite.RD.TextureRect.Height = 8;
		sprite.PixelsToUnits = 100;
		ChannelInfo channel = sprite.RD.VertexData!.Channels!.AddNew();
		channel.Dimension = 3;
		sprite.RD.VertexData.Data = new byte[36];
		ISubMesh subMesh = sprite.RD.SubMeshes!.AddNew();
		subMesh.VertexCount = (uint)vertexCount;
		subMesh.IndexCount = (uint)indexCount;
		sprite.RD.IndexBuffer = [0, 0, 1, 0, 2, 0];
		ISpriteMetaData entry = SpriteMetaData.Create(collection.Version);

		SpriteSheetEntry.Fill(entry, sprite, null);

		using (Assert.Multiple())
		{
			await Assert.That(entry.Name.String).IsEqualTo("Hat");
			await Assert.That(entry.Rect.X).IsEqualTo(16);
			await Assert.That(entry.Rect.Width).IsEqualTo(32);
			await Assert.That(entry.Outline!.Count).IsEqualTo(0);
			await Assert.That(SkipReport.ForExport(sprite).GetItems().Single().ToString()).StartsWith("Sprite 'Hat' (path ID 1)").And.Contains($"has a damaged shape: {reason}");
		}
	}

	private static bool TryGenerate(MeshOutlineGenerator generator)
	{
		try
		{
			generator.GenerateOutlines();
			return true;
		}
		catch (Exception ex) when (ex is InvalidDataException or ArgumentOutOfRangeException)
		{
			return false;
		}
	}
}
