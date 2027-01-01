using AssetRipper.Assets;
using AssetRipper.Assets.Bundles;
using AssetRipper.Export.UnityProjects;
using AssetRipper.Export.UnityProjects.EngineAssets;
using AssetRipper.IO.Files;
using AssetRipper.Primitives;
using AssetRipper.SourceGenerated;
using AssetRipper.SourceGenerated.Classes.ClassID_1113;
using AssetRipper.SourceGenerated.Classes.ClassID_1120;
using AssetRipper.SourceGenerated.Classes.ClassID_43;
using AssetRipper.SourceGenerated.Extensions;

namespace AssetRipper.Export.Tests.Lighting;

/// <summary>
/// Assets in the files of a game can be copies of engine assets. Generated assets never are.
/// </summary>
internal class GeneratedAssetRedirectTests
{
	private static readonly UnityVersion Version = UnityVersion.Parse("6000.0.79f1");

	/// <summary>
	/// Static mesh separation names its meshes after the game objects and only creates one if the built-in cube has another geometry.
	/// </summary>
	[Test]
	public async Task GeneratedMeshThatLooksLikeTheBuiltInCubeIsNotReplaced()
	{
		IMesh mesh = AssetCreator.CreateCollection(Version).CreateMesh();
		MakeItLookLikeACube(mesh);

		await Assert.That(TryRedirect(mesh, out _)).IsFalse();
	}

	[Test]
	public async Task CopyOfTheBuiltInCubeInAGameFileIsReplaced()
	{
		IMesh mesh = CreateGameFile("sharedassets0.assets").Add<IMesh>(ClassIDType.Mesh);
		MakeItLookLikeACube(mesh);

		await Assert.That(TryRedirect(mesh, out MetaPtr pointer)).IsTrue();
		await Assert.That(pointer).IsEqualTo(new MetaPtr(10202, PredefinedAssetCache.EGUID, AssetType.Internal));
	}

	[Test]
	public async Task CopyOfBuiltInLightmapParametersInAGameFileIsReplaced()
	{
		ILightmapParameters parameters = CreateGameFile("sharedassets0.assets").Add<ILightmapParameters>(ClassIDType.LightmapParameters);
		parameters.Name = "Default-Medium";

		await Assert.That(TryRedirect(parameters, out MetaPtr pointer)).IsTrue();
		await Assert.That(pointer.GUID).IsEqualTo(PredefinedAssetCache.FGUID);
	}

	[Test]
	public async Task LightingDataInTheEngineFileIsReplaced()
	{
		ILightingDataAsset asset = CreateGameFile("unity_builtin_extra").Add<ILightingDataAsset>(ClassIDType.LightingDataAsset, 20201);
		asset.Name = "LightingData";

		await Assert.That(TryRedirect(asset, out MetaPtr pointer)).IsTrue();
		await Assert.That(pointer).IsEqualTo(new MetaPtr(20201, PredefinedAssetCache.FGUID, AssetType.Internal));
	}

	[Test]
	public async Task LightingDataOfAGameIsNotReplacedBecauseOfItsName()
	{
		ILightingDataAsset asset = CreateGameFile("sharedassets0.assets").Add<ILightingDataAsset>(ClassIDType.LightingDataAsset);
		asset.Name = "LightingData";
		asset.LightmappedRendererData.AddNew();

		await Assert.That(TryRedirect(asset, out _)).IsFalse();
	}

	private static GameFileCollection CreateGameFile(string name) => new(new GameBundle(), name, Version);

	private static void MakeItLookLikeACube(IMesh mesh)
	{
		mesh.Name = "Cube";
		mesh.VertexData.VertexCount = 24;
		mesh.SubMeshes.AddNew();
		mesh.LocalAABB.Extent.SetValues(0.5f, 0.5f, 0.5f);
	}

	private static bool TryRedirect(IUnityObjectBase asset, out MetaPtr pointer)
	{
		EngineAssetsExporter exporter = EngineAssetsExporter.CreateFromEmbeddedData(Version);
		if (exporter.TryCreateCollection(asset, out IExportCollection? collection))
		{
			pointer = ((SingleRedirectExportCollection)collection).Pointer;
			return true;
		}
		pointer = default;
		return false;
	}
}
