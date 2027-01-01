using AssetRipper.Assets;
using AssetRipper.Import.Skipping;

namespace AssetRipper.Export;

/// <summary>
/// Creates the export collections of a game, and leaves out the assets for which no collection can be created.
/// </summary>
/// <typeparam name="T">The type of the collections.</typeparam>
/// <param name="queued">Receives the assets that are in a collection.</param>
/// <param name="skipped">Receives the assets that are left out.</param>
public sealed class CollectionCreator<T>(HashSet<IUnityObjectBase> queued, SkipReport skipped) where T : class
{
	private static SkipStep Preparing { get; } = new("could not be prepared for the export", "It is not exported, together with the assets that would be in the same file, and references to them are missing.");

	/// <summary>
	/// The main assets of the collections that could not be created. The other assets of such a collection would fail for the same reason.
	/// </summary>
	private readonly HashSet<IUnityObjectBase> failedMainAssets = [];

	/// <summary>
	/// Creates the collection of an asset, and queues every asset in it.
	/// </summary>
	/// <param name="asset">The asset.</param>
	/// <param name="create">Creates the collection.</param>
	/// <param name="getAssets">Gets the assets of the collection.</param>
	/// <returns>The collection, or null if the asset is left out.</returns>
	public T? TryCreate(IUnityObjectBase asset, Func<IUnityObjectBase, T> create, Func<T, IEnumerable<IUnityObjectBase>> getAssets)
	{
		IUnityObjectBase? mainAsset = asset.MainAsset;
		if (mainAsset is not null && failedMainAssets.Contains(mainAsset))
		{
			return null;
		}
		try
		{
			T collection = create(asset);
			foreach (IUnityObjectBase element in getAssets(collection))
			{
				queued.Add(element);
			}
			return collection;
		}
		catch (Exception ex) when (SkippableFailure.IsSkippable(ex))
		{
			skipped.Add(asset, Preparing, ex);
			if (mainAsset is not null)
			{
				failedMainAssets.Add(mainAsset);
			}
			return null;
		}
	}
}
