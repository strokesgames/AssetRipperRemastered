using AssetRipper.Assets;
using AssetRipper.Import.Skipping;
using AssetRipper.SourceGenerated.Classes.ClassID_1;
using AssetRipper.SourceGenerated.Classes.ClassID_2;

namespace AssetRipper.Processing.Editor;

/// <summary>
/// Converts assets for the editor, and decides what happens to those whose conversion stopped halfway.
/// </summary>
/// <remarks>
/// The conversion of a game object or component only fills in settings that a game does not store. Without them it is still the
/// object of the game, and leaving it out would take its children and its scene apart, so it is kept.
/// The conversion of an animation clip or a settings asset creates its content, so a half converted one is taken out.
/// </remarks>
internal static class IncompleteEditorFormat
{
	/// <summary>
	/// Converts the assets one after the other.
	/// </summary>
	public static void ForEach(GameData gameData, IEnumerable<IUnityObjectBase> assets, Action<IUnityObjectBase> convert)
	{
		SkipReport skipped = gameData.GetSkipReport();
		List<IUnityObjectBase> incomplete = [];
		foreach (IUnityObjectBase asset in assets)
		{
			if (!Convert(skipped, asset, convert))
			{
				incomplete.Add(asset);
			}
		}
		TakeOut(incomplete);
	}

	/// <summary>
	/// Converts the assets on several threads.
	/// </summary>
	public static void ParallelForEach(GameData gameData, IEnumerable<IUnityObjectBase> assets, Action<IUnityObjectBase> convert)
	{
		SkipReport skipped = gameData.GetSkipReport();
		List<IUnityObjectBase> incomplete = [];
		Parallel.ForEach(assets, asset =>
		{
			if (!Convert(skipped, asset, convert))
			{
				lock (incomplete)
				{
					incomplete.Add(asset);
				}
			}
		});
		TakeOut(incomplete);
	}

	private static bool Convert(SkipReport skipped, IUnityObjectBase asset, Action<IUnityObjectBase> convert)
	{
		return skipped.Run(asset, IsKept(asset) ? SkipSteps.EditorValues : SkipSteps.EditorFormat, convert);
	}

	/// <summary>
	/// Taking out an asset changes its collection, so it waits until no thread reads the collections.
	/// </summary>
	private static void TakeOut(List<IUnityObjectBase> incomplete)
	{
		foreach (IUnityObjectBase asset in incomplete)
		{
			if (!IsKept(asset))
			{
				SkipReport.TakeOut(asset);
			}
		}
	}

	private static bool IsKept(IUnityObjectBase asset) => asset is IGameObject or IComponent;
}
