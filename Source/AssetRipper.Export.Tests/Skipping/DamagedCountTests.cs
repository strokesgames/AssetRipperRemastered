using AssetRipper.Assets.Bundles;
using AssetRipper.Assets.Collections;
using AssetRipper.Export.Tests.Models;
using AssetRipper.Import.AssetCreation;
using AssetRipper.Import.Skipping;
using AssetRipper.Import.Structure.Assembly.Managers;
using AssetRipper.IO.Files;
using AssetRipper.IO.Files.SerializedFiles;
using AssetRipper.Primitives;
using AssetRipper.Processing;
using AssetRipper.Processing.Configuration;
using AssetRipper.Processing.Editor;
using AssetRipper.SourceGenerated.Classes.ClassID_156;
using AssetRipper.SourceGenerated.Classes.ClassID_43;
using AssetRipper.SourceGenerated.Classes.ClassID_74;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Subclasses.CompressedMesh;
using System.Numerics;

namespace AssetRipper.Export.Tests.Skipping;

/// <summary>
/// A damaged count in an asset asks for more memory than there is. A computer whose memory is full ends the export, but here only this
/// asset is lost.
/// </summary>
internal class DamagedCountTests
{
	/// <summary>
	/// An uncompressed mesh has all these vectors too, with no items.
	/// </summary>
	[Test]
	[Arguments(nameof(ICompressedMesh.Vertices))]
	[Arguments(nameof(ICompressedMesh.Normals))]
	[Arguments(nameof(ICompressedMesh.Tangents))]
	[Arguments(nameof(ICompressedMesh.Weights))]
	[Arguments(nameof(ICompressedMesh.Triangles))]
	[Arguments(nameof(ICompressedMesh.FloatColors))]
	public async Task MeshWithADamagedCountIsTheOnlyOneThatIsMissing(string vector)
	{
		ModelTestGame game = new();
		ICompressedMesh damaged = CreateMesh(game, "Damaged").CompressedMesh;
		switch (vector)
		{
			case nameof(ICompressedMesh.Vertices):
				damaged.Vertices.NumItems = int.MaxValue;
				break;
			case nameof(ICompressedMesh.Normals):
				damaged.Normals.NumItems = int.MaxValue;
				break;
			case nameof(ICompressedMesh.Tangents):
				damaged.Tangents.NumItems = int.MaxValue;
				break;
			case nameof(ICompressedMesh.Weights):
				damaged.Weights.NumItems = int.MaxValue;
				break;
			case nameof(ICompressedMesh.Triangles):
				damaged.Triangles.NumItems = int.MaxValue;
				break;
			default:
				damaged.FloatColors!.NumItems = int.MaxValue;
				break;
		}
		CreateMesh(game, "Intact");

		await AssertOnlyIntactIsExported(game, "There is not enough data for 21474836");
	}

	[Test]
	[Arguments(uint.MaxValue)]
	[Arguments(0x7FFFFFF0u)]
	[Arguments(0x08000000u)]
	public async Task MeshWithADamagedNumberOfVerticesIsTheOnlyOneThatIsMissing(uint vertexCount)
	{
		ModelTestGame game = new();
		CreateMesh(game, "Damaged").VertexData.VertexCount = vertexCount;
		CreateMesh(game, "Intact");

		await AssertOnlyIntactIsExported(game, "");
	}

	[Test]
	public async Task TerrainWithADamagedResolutionIsTheOnlyOneThatIsMissing()
	{
		ModelTestGame game = new();
		CreateTerrain(game, "Damaged").Heightmap.Resolution = int.MaxValue;
		CreateTerrain(game, "Intact");

		await AssertOnlyIntactIsExported(game, "There are 4 heights for a terrain of 2147483647 x 2147483647.");
	}

	/// <summary>
	/// The curves of a clip are a list of frames, and each frame starts with its time and the number of its keys.
	/// </summary>
	[Test]
	public async Task ClipWithADamagedNumberOfKeysIsTheOnlyOneThatIsMissing()
	{
		ProcessedAssetCollection collection = AssetCreator.CreateCollection(UnityVersion.V_2022);
		collection.SetLayout(UnityVersion.V_2022, BuildTarget.StandaloneWin64Player, TransferInstructionFlags.SerializeGameRelease);
		IAnimationClip damaged = collection.CreateAnimationClip();
		damaged.Name = "Damaged";
		damaged.MuscleClip_C74!.Clip.Data.StreamedClip.Data.AddRange([0, int.MaxValue]);
		IAnimationClip intact = collection.CreateAnimationClip();
		intact.Name = "Intact";
		GameData gameData = new((GameBundle)collection.Bundle, collection.Version, new BaseManager(_ => { }), null);

		new EditorFormatProcessor(BundledAssetsExportMode.DirectExport).Process(gameData);

		using (Assert.Multiple())
		{
			await Assert.That(collection.Assets[damaged.PathID]).IsTypeOf<SkippedObject>();
			await Assert.That(collection.Assets[intact.PathID]).IsEqualTo(intact);
			await Assert.That(SkipReport.ForLoading(gameData.GameBundle).GetItems().Single().ToString())
				.StartsWith("AnimationClip 'Damaged' (path ID 1)").And.Contains("There is not enough data for 2147483647 curves.");
		}
	}

	private static async Task AssertOnlyIntactIsExported(ModelTestGame game, string reason)
	{
		VirtualFileSystem fileSystem = game.Export();

		string[] models = fileSystem.Directory.GetFiles("/output", "*.glb", SearchOption.AllDirectories);
		using (Assert.Multiple())
		{
			await Assert.That(string.Join(' ', models.Select(path => Path.GetFileNameWithoutExtension(path)))).IsEqualTo("Intact");
			await Assert.That(SkipReport.ForExport((GameBundle)game.Collection.Bundle).GetItems().Single().ToString()).Contains("Damaged").And.Contains(reason);
		}
	}

	private static IMesh CreateMesh(ModelTestGame game, string name)
	{
		return game.CreateMesh(name, ModelTestGame.CreateTriangles(new Vector3(0, 0, 0), new Vector3(0, 1, 0), new Vector3(1, 0, 0)));
	}

	private static ITerrainData CreateTerrain(ModelTestGame game, string name)
	{
		ITerrainData terrain = game.Collection.CreateTerrainData();
		terrain.Name = name;
		terrain.Heightmap.Resolution = 2;
		terrain.Heightmap.Scale.SetValues(1, 1, 1);
		terrain.Heightmap.Heights.AddRange([0, 1, 2, 3]);
		return terrain;
	}
}
