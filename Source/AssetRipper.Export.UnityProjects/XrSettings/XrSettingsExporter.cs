using AssetRipper.Assets;

namespace AssetRipper.Export.UnityProjects.XrSettings;

/// <summary>
/// Hands out the prepared files for the assets that belong to them. All other assets go to the next exporter.
/// </summary>
internal sealed class XrSettingsExporter : IAssetExporter
{
	private readonly Dictionary<IUnityObjectBase, PerBuildTargetExportCollection> collections = [];

	/// <summary>
	/// Prepares a file for some settings.
	/// </summary>
	public PerBuildTargetExportCollection Add(PerBuildTargetSettings settings)
	{
		PerBuildTargetExportCollection collection = new(this, settings);
		foreach (IUnityObjectBase asset in collection.Assets)
		{
			collections.TryAdd(asset, collection);
		}
		return collection;
	}

	public bool TryCreateCollection(IUnityObjectBase asset, [NotNullWhen(true)] out IExportCollection? exportCollection)
	{
		bool found = collections.TryGetValue(asset, out PerBuildTargetExportCollection? collection);
		exportCollection = collection;
		return found;
	}

	public AssetType ToExportType(IUnityObjectBase asset)
	{
		return AssetType.Serialized;
	}

	public bool ToUnknownExportType(Type type, out AssetType assetType)
	{
		assetType = AssetType.Serialized;
		return true;
	}
}
