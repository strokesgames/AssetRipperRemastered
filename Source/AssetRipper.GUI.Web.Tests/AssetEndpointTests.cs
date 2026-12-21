using AssetRipper.Assets;
using AssetRipper.Assets.Bundles;
using AssetRipper.Assets.Collections;
using AssetRipper.GUI.Web.Pages.Assets;
using AssetRipper.GUI.Web.Paths;
using AssetRipper.Primitives;
using AssetRipper.SourceGenerated.Classes.ClassID_49;
using AssetRipper.SourceGenerated.Extensions;

namespace AssetRipper.GUI.Web.Tests;

/// <summary>
/// The parts of the asset endpoints that find an asset from its JSON path and serve its text.
/// </summary>
internal class AssetEndpointTests
{
	[Test]
	public async Task AssetIsFoundAgainFromItsJsonPath()
	{
		ITextAsset notes = CreateNotes(out GameBundle gameBundle);

		string json = notes.GetPath().ToJson();
		bool found = gameBundle.TryGetAsset(AssetPath.FromJson(json), out IUnityObjectBase? asset);

		using (Assert.Multiple())
		{
			await Assert.That(found).IsTrue();
			await Assert.That(ReferenceEquals(asset, notes)).IsTrue();
		}
	}

	[Test]
	public async Task PathOfAMissingAssetFindsNothing()
	{
		ITextAsset notes = CreateNotes(out GameBundle gameBundle);

		AssetPath missing = notes.GetPath() with { PathID = notes.PathID + 1000 };

		await Assert.That(gameBundle.TryGetAsset(missing, out _)).IsFalse();
	}

	[Test]
	public async Task TextAssetIsServedAsATextFile()
	{
		ITextAsset notes = CreateNotes(out _);

		using (Assert.Multiple())
		{
			await Assert.That(AssetAPI.HasText(notes)).IsTrue();
			await Assert.That(AssetAPI.TryGetText(notes)).IsEqualTo("Line one\nLine two");
			await Assert.That(AssetAPI.GetTextFileName(notes)).IsEqualTo("Notes.txt");
		}
	}

	private static ITextAsset CreateNotes(out GameBundle gameBundle)
	{
		ProcessedAssetCollection collection = AssetCreator.CreateCollection(UnityVersion.V_2022);
		gameBundle = (GameBundle)collection.Bundle.GetRoot();
		ITextAsset notes = collection.CreateTextAsset();
		notes.Name = "Notes";
		notes.Script_C49 = "Line one\nLine two";
		return notes;
	}
}
