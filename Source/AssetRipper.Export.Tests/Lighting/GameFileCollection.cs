using AssetRipper.Assets;
using AssetRipper.Assets.Bundles;
using AssetRipper.Assets.Collections;
using AssetRipper.Assets.Metadata;
using AssetRipper.IO.Files;
using AssetRipper.IO.Files.SerializedFiles;
using AssetRipper.Primitives;
using AssetRipper.SourceGenerated;

namespace AssetRipper.Export.Tests.Lighting;

/// <summary>
/// Stands for a file of a game, unlike a <see cref="ProcessedAssetCollection"/>, whose assets were generated.
/// </summary>
internal sealed class GameFileCollection : VirtualAssetCollection
{
	public GameFileCollection(Bundle bundle, string name, UnityVersion version) : base(bundle)
	{
		Name = name;
		Version = version;
		OriginalVersion = version;
		Platform = BuildTarget.StandaloneWin64Player;
		Flags = TransferInstructionFlags.SerializeGameRelease;
	}

	public T Add<T>(ClassIDType classID) where T : IUnityObjectBase
	{
		return Add<T>(classID, Count + 1);
	}

	public T Add<T>(ClassIDType classID, long pathID) where T : IUnityObjectBase
	{
		IUnityObjectBase asset = AssetFactory.Create(new AssetInfo(this, pathID, (int)classID));
		AddAsset(asset);
		return (T)asset;
	}
}
