using AssetRipper.Assets.Bundles;
using AssetRipper.Assets.Collections;
using AssetRipper.Import.Structure.Assembly;
using AssetRipper.IO.Files;
using AssetRipper.SourceGenerated.Classes.ClassID_114;
using System.Runtime.CompilerServices;

namespace AssetRipper.Import.Skipping;

/// <summary>
/// Reports the scripts whose fields could not be read from the data of the assets that use them.
/// </summary>
/// <remarks>
/// Such an asset is exported without the values of these fields. Most of them are read when they are needed for the first time, which can
/// be while the game is exported. Thousands of assets can use the same script, so every script is reported once per game.
/// </remarks>
public sealed class UnreadableScriptFields
{
	private static SkipStep ReadingFields { get; } = new("has fields that could not be read", "This asset, and others with the same problem, are exported without the values of the script's fields.");
	private static SkipStep ReadingFieldsOfAssets { get; } = new("could not be read", "These assets are exported without the values of the fields.");

	private static readonly ConditionalWeakTable<GameBundle, UnreadableScriptFields> Games = new();

	private readonly Lock gate = new();
	private readonly HashSet<string> scripts = new(StringComparer.Ordinal);
	private int assetCount;

	/// <summary>
	/// Counts an asset whose script fields could not be read. The first one of every script is added to the loading report.
	/// </summary>
	internal static void Add(IMonoBehaviour asset)
	{
		if (SkipReport.GetGameBundle(asset) is { } gameBundle)
		{
			Games.GetValue(gameBundle, static _ => new()).Add(asset, SkipReport.ForLoading(gameBundle));
		}
	}

	/// <summary>
	/// Counts the assets whose script fields could not be read while the files were loaded. That is possible when a file describes the fields.
	/// </summary>
	/// <remarks>
	/// The assets of the engine have no script, and are only there because others refer to them.
	/// </remarks>
	internal static void AddFrom(GameBundle gameBundle)
	{
		foreach (AssetCollection collection in gameBundle.FetchAssetCollections().Where(collection => !SpecialFileNames.IsDefaultResourceOrBuiltinExtra(collection.Name)))
		{
			foreach (IMonoBehaviour asset in collection.OfType<IMonoBehaviour>().Where(asset => asset.Structure is null))
			{
				Add(asset);
			}
		}
	}

	/// <summary>
	/// Adds the number of all these assets in a game to the report of a project export. Call it when every asset was exported.
	/// </summary>
	public static void AddTo(SkipReport exportReport, GameBundle gameBundle)
	{
		if (!Games.TryGetValue(gameBundle, out UnreadableScriptFields? fields))
		{
			return;
		}
		string assets;
		string reason;
		lock (fields.gate)
		{
			assets = fields.assetCount == 1 ? "1 asset" : $"{fields.assetCount} assets";
			reason = $"The data does not have the form of {(fields.scripts.Count == 1 ? "the script" : $"the {fields.scripts.Count} scripts")}.";
		}
		exportReport.Add(new SkippedItem($"The script fields of {assets}", null, ReadingFieldsOfAssets, reason));
	}

	private void Add(IMonoBehaviour asset, SkipReport loadingReport)
	{
		string script = asset.ScriptP?.GetFullName() ?? "";
		bool isNew;
		lock (gate)
		{
			assetCount++;
			isNew = scripts.Add(script);
		}
		if (isNew)
		{
			string reason = $"The data of {SkippedName.Of(asset)} in '{SkippedName.OfFile(asset)}' does not have the form of the script.";
			loadingReport.Add(new SkippedItem(script.Length == 0 ? "A missing script" : $"Script '{script}'", null, ReadingFields, reason));
		}
	}
}
