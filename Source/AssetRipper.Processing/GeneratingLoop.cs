using AssetRipper.Assets;
using AssetRipper.Assets.Collections;
using AssetRipper.Import.Skipping;

namespace AssetRipper.Processing;

/// <summary>
/// A loop that creates new assets from existing ones.
/// </summary>
internal static class GeneratingLoop
{
	/// <summary>
	/// Runs an action for every thing. When it throws, the assets it created up to there are taken out again.
	/// </summary>
	/// <param name="skipped">Receives what was left out.</param>
	/// <param name="things">What the assets are created from.</param>
	/// <param name="collections">Receive the new assets.</param>
	/// <param name="step">Describes the action.</param>
	/// <param name="action">The action.</param>
	/// <param name="onFailure">Gives what was left out a defined state, or null if it can stay as it is. It is called after the last action.</param>
	public static void ForEachGenerating<T>(this SkipReport skipped, IEnumerable<T> things, ProcessedAssetCollection[] collections, SkipStep step, Action<T> action, Action<T>? onFailure = null) where T : notnull
	{
		List<IUnityObjectBase> incomplete = [];
		skipped.ForEach(things, step, thing =>
		{
			// The path IDs of the new assets are consecutive and start at 1.
			int[] existing = Array.ConvertAll(collections, collection => collection.Count);
			bool finished = false;
			try
			{
				action(thing);
				finished = true;
			}
			finally
			{
				if (!finished)
				{
					for (int i = 0; i < collections.Length; i++)
					{
						incomplete.AddRange(collections[i].Where(asset => asset.PathID > existing[i]));
					}
				}
			}
		}, onFailure);
		incomplete.ForEach(SkipReport.TakeOut);
	}
}
