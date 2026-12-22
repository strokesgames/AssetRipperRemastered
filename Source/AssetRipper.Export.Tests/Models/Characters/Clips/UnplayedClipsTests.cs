using AssetRipper.Export.Configuration;
using AssetRipper.Export.Modules.Models.Characters.Clips;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using AssetRipper.SourceGenerated.Classes.ClassID_74;

namespace AssetRipper.Export.Tests.Models.Characters.Clips;

/// <summary>
/// Clips that only scripts know.
/// </summary>
internal class UnplayedClipsTests
{
	[Test]
	public async Task ClipsWithoutAnObjectAreCounted()
	{
		using (Assert.Multiple())
		{
			await Assert.That(UnplayedClips.Count(CreateGame().Collection)).IsEqualTo(2).Because("a controller that no object uses does not count");
			await Assert.That(UnplayedClips.Count(new ModelTestGame().Collection)).IsEqualTo(0);
		}
	}

	// The test listens to the static logger, so it runs alone.
	[Test, NotInParallel]
	public async Task TheNumberIsLoggedOnceWithTheSetting()
	{
		const string expected = "Info: Animation clips that are in no GLB file, because no object of the game names them: 2.";
		FullConfiguration settings = new();
		settings.ExportSettings.IncludeCharactersInModels = true;

		List<string> with = CapturedLog.Run(() => CreateGame().Export(settings));
		List<string> without = CapturedLog.Run(() => CreateGame().Export());
		List<string> withoutClips = CapturedLog.Run(() => new ModelTestGame().Export(settings));

		using (Assert.Multiple())
		{
			await Assert.That(with.Count(line => line == expected)).IsEqualTo(1);
			await Assert.That(without.Concat(withoutClips).Any(line => line.Contains("Animation clips", StringComparison.Ordinal))).IsFalse();
		}
	}

	/// <summary>
	/// A game with two characters that share a clip, a clip in a controller without an object, and a clip that nothing names.
	/// </summary>
	private static ModelTestGame CreateGame()
	{
		ModelTestGame game = new();
		IAnimationClip walk = new TestClip(game, "Walk", 1).Clip;
		foreach (string name in new[] { "Character", "Other" })
		{
			ITransform character = game.CreateObject(name);
			game.AddAnimator(character, walk);
			game.CreatePrefab(character);
		}
		game.CreateController(new TestClip(game, "Run", 1).Clip);
		_ = new TestClip(game, "Dance", 1);
		return game;
	}
}
