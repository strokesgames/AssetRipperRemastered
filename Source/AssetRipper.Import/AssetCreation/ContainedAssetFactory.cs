using AssetRipper.Assets;
using AssetRipper.Assets.Generics;
using AssetRipper.Assets.IO;
using AssetRipper.Assets.Metadata;
using AssetRipper.Import.Skipping;
using AssetRipper.IO.Files;
using AssetRipper.IO.Files.SerializedFiles;
using AssetRipper.IO.Files.SerializedFiles.Parser;
using AssetRipper.SourceGenerated;

namespace AssetRipper.Import.AssetCreation;

/// <summary>
/// Keeps an object that cannot be loaded from ending the load of the whole game, and reports every asset that could not be read.
/// </summary>
/// <param name="factory">Reads the assets.</param>
/// <param name="report">Receives the assets that could not be read.</param>
public sealed class ContainedAssetFactory(AssetFactoryBase factory, SkipReport report) : AssetFactoryBase
{
	private static SkipStep Reading { get; } = new("could not be read", "It is not exported, and references to it are missing.");
	private static SkipStep Adding { get; } = new("could not be loaded", "It is not exported. The first asset with the same path ID is kept.");

	/// <inheritdoc/>
	/// <returns>
	/// The asset, an <see cref="UnreadableObject"/> with its data if reading it failed, or null if the collection cannot hold it.
	/// </returns>
	public override IUnityObjectBase? ReadAsset(AssetInfo assetInfo, ReadOnlyArraySegment<byte> assetData, SerializedType? assetType, SerializedFile file)
	{
		if (assetInfo.PathID == 0 || assetInfo.Collection.Assets.ContainsKey(assetInfo.PathID))
		{
			string reason = assetInfo.PathID == 0 ? "The path ID 0 stands for no asset." : "Another asset of the file has the same path ID.";
			report.Add(new SkippedItem(Describe(assetInfo), SkippedName.OfFile(assetInfo.Collection), Adding, reason));
			return null;
		}

		IUnityObjectBase? asset;
		try
		{
			asset = factory.ReadAsset(assetInfo, assetData, assetType, file);
		}
		catch (Exception ex) when (SkippableFailure.IsSkippable(ex))
		{
			UnreadableObject unreadable = new(assetInfo, assetData.ToArray());
			report.Add(unreadable, Reading, ex);
			return unreadable;
		}
		if (asset is UnreadableObject && !assetInfo.Collection.Version.LessThan(3, 5))
		{
			// The factory logged why. Assets of Unity versions before 3.5 are never readable, so they are not reported one by one.
			report.Add(new SkippedItem(SkippedName.Of(asset), SkippedName.OfFile(asset), Reading, "The data does not have the form that this type of asset has."));
		}
		return asset;
	}

	private static string Describe(AssetInfo assetInfo) => $"{(ClassIDType)assetInfo.ClassID} (path ID {assetInfo.PathID})";
}
