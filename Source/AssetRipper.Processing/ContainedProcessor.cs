namespace AssetRipper.Processing;

/// <summary>
/// Runs a processor so that its failure does not end the load.
/// </summary>
/// <remarks>
/// The processors leave out single assets themselves. This only catches what fails outside of their loops.
/// </remarks>
public static class ContainedProcessor
{
	/// <summary>
	/// Runs <paramref name="processor"/>. An exception is added to the skip report of the game.
	/// </summary>
	public static void Run(IAssetProcessor processor, GameData gameData)
	{
		gameData.GetSkipReport().Try($"Processing step '{processor.GetType().Name}'", null, SkipSteps.Processor, () => processor.Process(gameData));
	}
}
