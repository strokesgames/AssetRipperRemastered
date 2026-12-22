using AssetRipper.Export.Configuration;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using AssetRipper.SourceGenerated.Classes.ClassID_43;

namespace AssetRipper.Export.Tests.Models;

/// <summary>
/// The hint that GLB files lack characters while the setting for them is off.
/// </summary>
// The tests listen to the static logger, so they run alone.
[NotInParallel]
internal class LeftOutCharactersTests
{
	[Test]
	public async Task LeftOutSkinnedMeshesAreCountedOnce()
	{
		ModelTestGame game = CreateGame();

		string[] lines = CapturedLog.Run(() => game.Export()).Where(line => line.Contains(nameof(ExportSettings.IncludeCharactersInModels), StringComparison.Ordinal)).ToArray();

		await Assert.That(string.Join('\n', lines)).IsEqualTo("Info: Skinned meshes left out of the GLB files: 3. The setting IncludeCharactersInModels includes them.");
	}

	[Test]
	public async Task NothingIsSaidWithTheSettingOrWithoutCharacters()
	{
		FullConfiguration settings = new();
		settings.ExportSettings.IncludeCharactersInModels = true;
		ModelTestGame empty = new();
		empty.CreatePrefab(empty.CreateObject("House"));

		List<string> log = [.. CapturedLog.Run(() => CreateGame().Export(settings)), .. CapturedLog.Run(() => empty.Export())];

		await Assert.That(log.Where(line => line.Contains("Skinned meshes left out", StringComparison.Ordinal))).IsEmpty();
	}

	private static ModelTestGame CreateGame()
	{
		ModelTestGame game = new();
		IMesh mesh = game.CreateMesh("Body", ModelTestGame.CreateTriangles(default, new(1, 0, 0), new(0, 1, 0)));
		for (int i = 0; i < 3; i++)
		{
			ITransform root = game.CreateObject($"Character{i}");
			game.AddSkinnedMesh(game.CreateObject("Body", root), mesh, root);
			game.CreatePrefab(root);
		}
		return game;
	}
}
