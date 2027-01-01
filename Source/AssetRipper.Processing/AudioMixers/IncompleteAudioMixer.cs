using AssetRipper.Import.Skipping;
using AssetRipper.SourceGenerated.Classes.ClassID_240;
using AssetRipper.SourceGenerated.Classes.ClassID_272;
using AssetRipper.SourceGenerated.Classes.ClassID_273;

namespace AssetRipper.Processing.AudioMixers;

/// <summary>
/// Takes out an audio mixer that could not be rebuilt.
/// </summary>
internal static class IncompleteAudioMixer
{
	/// <summary>
	/// Takes out the mixer, and its groups and snapshots, which exist only as parts of it.
	/// </summary>
	public static void TakeOut(GameData gameData, IAudioMixer mixer)
	{
		List<IAudioMixerGroup> groups = gameData.GameBundle.FetchAssets().OfType<IAudioMixerGroup>().Where(group => group.MainAsset == mixer).ToList();
		List<IAudioMixerSnapshot> snapshots = mixer.Snapshots_C240P.WhereNotNull().ToList();
		groups.ForEach(SkipReport.TakeOut);
		snapshots.ForEach(SkipReport.TakeOut);
		SkipReport.TakeOut(mixer);
	}
}
