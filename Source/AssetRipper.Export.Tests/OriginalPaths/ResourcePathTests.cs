using AssetRipper.Assets.Bundles;
using AssetRipper.Assets.Collections;
using AssetRipper.Assets.Generics;
using AssetRipper.Export.Configuration;
using AssetRipper.Export.UnityProjects;
using AssetRipper.Import.Structure.Assembly.Managers;
using AssetRipper.IO.Files;
using AssetRipper.Primitives;
using AssetRipper.Processing;
using AssetRipper.Processing.Configuration;
using AssetRipper.Processing.Scenes;
using AssetRipper.SourceGenerated;
using AssetRipper.SourceGenerated.Classes.ClassID_147;
using AssetRipper.SourceGenerated.Classes.ClassID_49;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Subclasses.PPtr_Object;

namespace AssetRipper.Export.Tests.OriginalPaths;

/// <summary>
/// Paths of assets in Resources folders, which Unity stores without a file extension.
/// </summary>
internal class ResourcePathTests
{
	[Test]
	[Arguments("Sample.creature", "usctext/sample.creature")]
	[Arguments("Moves", "usctext/moves")]
	[Arguments("v1.2.3", "v1.2.3")]
	public async Task PeriodInAResourcePathBelongsToTheName(string name, string resourcePath)
	{
		GameData gameData = CreateGame(name, resourcePath);
		ITextAsset textAsset = gameData.GameBundle.FetchAssets().OfType<ITextAsset>().Single();
		using (Assert.Multiple())
		{
			await Assert.That(textAsset.OriginalName).IsEqualTo(name);
			await Assert.That(textAsset.OriginalExtension).IsNull();
		}
	}

	[Test]
	public async Task TextAssetWithAPeriodInItsNameKeepsATextExtension()
	{
		GameData gameData = CreateGame("Sample.creature", "usctext/sample.creature");
		VirtualFileSystem fileSystem = new();
		new ExportHandler(new FullConfiguration()).Export(gameData, "output", fileSystem);

		string[] files = fileSystem.Directory.GetFiles("/output", "*", SearchOption.AllDirectories)
			.Where(path => path.Contains("Sample", StringComparison.OrdinalIgnoreCase))
			.Order(StringComparer.Ordinal)
			.ToArray();
		await Assert.That(string.Join(' ', files)).IsEqualTo(
			"/output/ExportedProject/Assets/Resources/usctext/Sample.creature.txt /output/ExportedProject/Assets/Resources/usctext/Sample.creature.txt.meta")
			.Because("Resources.Load(\"usctext/Sample.creature\") has to find the asset in the exported project");
	}

	/// <summary>
	/// Creates a game with one text asset in a Resources folder and restores its original path.
	/// </summary>
	private static GameData CreateGame(string name, string resourcePath)
	{
		ProcessedAssetCollection collection = AssetCreator.CreateCollection(UnityVersion.V_2022);
		ITextAsset textAsset = collection.CreateTextAsset();
		textAsset.Name = name;
		textAsset.Script_C49 = "plain text";

		IResourceManager resourceManager = collection.CreateAsset((int)ClassIDType.ResourceManager, ResourceManager.Create);
		AccessPairBase<Utf8String, IPPtr_Object> entry = resourceManager.Container.AddNew();
		entry.Key = resourcePath;
		entry.Value.SetAsset(collection, textAsset);

		GameData gameData = new((GameBundle)collection.Bundle, collection.Version, new BaseManager((s) => { }), null);
		new OriginalPathProcessor(BundledAssetsExportMode.DirectExport).Process(gameData);
		return gameData;
	}
}
