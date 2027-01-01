using AssetRipper.Primitives;
using System.Text.RegularExpressions;

namespace AssetRipper.Export.Tests.Lighting;

/// <summary>
/// Since Unity 2023.2, there is an engine asset with the class and the name of the lighting data that is generated for the scenes.
/// </summary>
internal partial class GeneratedLightingDataTests
{
	private const string Unity2022 = "2022.3.62f3";
	private const string Unity60 = "6000.0.79f1";
	private const string Unity63 = "6000.3.30f1";
	private const string Unity65 = "6000.5.3f1";

	[Test]
	[Arguments(Unity2022)]
	[Arguments(Unity60)]
	[Arguments(Unity63)]
	[Arguments(Unity65)]
	public async Task SceneWithLightmapsKeepsItsLightingData(string version)
	{
		LightingTestGame game = new(UnityVersion.Parse(version));
		game.UseBakedLighting();
		game.AddLightmap();
		game.AddRenderer("Floor", 0);

		await AssertHasItsOwnLightingData(game, "m_Lightmap: {fileID: 2800000");
	}

	[Test]
	[Arguments(Unity2022)]
	[Arguments(Unity60)]
	[Arguments(Unity63)]
	[Arguments(Unity65)]
	public async Task SceneWithOnlyLightProbesKeepsItsLightingData(string version)
	{
		LightingTestGame game = new(UnityVersion.Parse(version));
		game.UseBakedLighting();

		await AssertHasItsOwnLightingData(game, "m_LightProbes: {fileID: 25800000");
	}

	[Test]
	public async Task LightmapsAreKeptWhenTheReflectionIsTheDefaultOne()
	{
		LightingTestGame game = new(UnityVersion.Parse(Unity60));
		game.UseDefaultLighting();
		game.AddLightmap();

		await AssertHasItsOwnLightingData(game, "m_Lightmap: {fileID: 2800000");
	}

	/// <summary>
	/// The object can be in a lightmap that is not in the build anymore.
	/// </summary>
	[Test]
	public async Task LightmappedObjectsAreKeptWhenTheReflectionIsTheDefaultOne()
	{
		LightingTestGame game = new(UnityVersion.Parse(Unity60));
		game.UseDefaultLighting();
		game.AddRenderer("Floor", 0);

		await AssertHasItsOwnLightingData(game, "lightmapIndex: 0");
	}

	[Test]
	public async Task LightProbesAreKeptWhenTheReflectionIsTheDefaultOne()
	{
		LightingTestGame game = new(UnityVersion.Parse(Unity60));
		game.UseDefaultLighting();
		game.AddLightProbes();

		await AssertHasItsOwnLightingData(game, "m_LightProbes: {fileID: 25800000");
	}

	/// <summary>
	/// The engine assets of a game can be in another bundle than the scene.
	/// </summary>
	[Test]
	[Arguments(Unity60)]
	[Arguments(Unity63)]
	[Arguments(Unity65)]
	public async Task SceneThatWasNeverBakedReferencesTheDefaultLightingWhenItsReflectionWasNotLoaded(string version)
	{
		LightingTestGame game = new(UnityVersion.Parse(version));
		LightingTestGame.PointToAnUnloadedFile(game.RenderSettings.GeneratedSkyboxReflection!);
		game.AddRenderer("Floor", ushort.MaxValue);

		(string scene, string? lightingData, _) = game.Export();

		using (Assert.Multiple())
		{
			await Assert.That(scene).Contains(LightingTestGame.BuiltInLightingData);
			await Assert.That(lightingData).IsNull();
		}
	}

	/// <summary>
	/// Only a bake makes light probes, so the reflection that was not loaded is not the default one either.
	/// </summary>
	[Test]
	public async Task BakedSceneKeepsItsLightingDataWhenNothingOfItWasLoaded()
	{
		LightingTestGame game = new(UnityVersion.Parse(Unity60));
		LightingTestGame.PointToAnUnloadedFile(game.RenderSettings.GeneratedSkyboxReflection!);
		LightingTestGame.PointToAnUnloadedFile(game.LightmapSettings.LightProbes);

		await AssertHasItsOwnLightingData(game, "m_BakedReflectionProbeCubemaps: []");
	}

	/// <summary>
	/// A scene from an older project can have no lighting data at all. The default lighting would give it light that it did not have.
	/// </summary>
	[Test]
	public async Task SceneWithoutAnyReflectionDoesNotGetTheDefaultLighting()
	{
		LightingTestGame game = new(UnityVersion.Parse(Unity60));

		await AssertHasItsOwnLightingData(game, "m_BakedReflectionProbeCubemaps: []");
	}

	[Test]
	[Arguments(Unity60)]
	[Arguments(Unity63)]
	[Arguments(Unity65)]
	public async Task SceneThatWasNeverBakedReferencesTheDefaultLighting(string version)
	{
		LightingTestGame game = new(UnityVersion.Parse(version));
		game.UseDefaultLighting();
		game.AddRenderer("Floor", ushort.MaxValue);

		(string scene, string? lightingData, _) = game.Export();

		using (Assert.Multiple())
		{
			await Assert.That(scene).Contains(LightingTestGame.BuiltInLightingData);
			await Assert.That(lightingData).IsNull();
		}
	}

	private static async Task AssertHasItsOwnLightingData(LightingTestGame game, string expectedContent)
	{
		(string scene, string? lightingData, string? meta) = game.Export();

		await Assert.That(lightingData).IsNotNull();
		string guid = GuidRegex().Match(meta!).Groups[1].Value;
		using (Assert.Multiple())
		{
			await Assert.That(scene).Contains($"m_LightingDataAsset: {{fileID: 112000000, guid: {guid}, type: 2}}");
			await Assert.That(lightingData!).Contains(expectedContent);
		}
	}

	[GeneratedRegex("^guid: ([0-9a-f]{32})", RegexOptions.Multiline)]
	private static partial Regex GuidRegex();
}
