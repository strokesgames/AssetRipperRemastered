using AssetRipper.Assets;
using AssetRipper.Assets.Collections;
using AssetRipper.Assets.Metadata;
using AssetRipper.Import.AssetCreation;
using AssetRipper.Import.Structure.Assembly.Managers;
using AssetRipper.IO.Files;
using AssetRipper.IO.Files.SerializedFiles;
using AssetRipper.Primitives;
using AssetRipper.SourceGenerated;
using AssetRipper.SourceGenerated.Extensions;

namespace AssetRipper.Import.Tests.AssetCreation;

/// <summary>
/// Reads the serialized data of an object from a player.
/// </summary>
internal static class Unity7AssetReader
{
	public static IUnityObjectBase Read(ClassIDType classID, UnityVersion version, byte[] data)
	{
		ProcessedAssetCollection collection = AssetCreator.CreateCollection(version);
		collection.SetLayout(version, BuildTarget.StandaloneWin64Player, TransferInstructionFlags.SerializeGameRelease);

		using BaseManager manager = new(_ => { });
		GameAssetFactory factory = new(manager);
		SerializedFile file = new SerializedFileBuilder().Build();
		return factory.ReadAsset(new AssetInfo(collection, 1, (int)classID), data, null, file)
			?? throw new InvalidOperationException("The factory returned no asset.");
	}
}
