using AssetRipper.Assets;
using AssetRipper.Import.Logging;
using AssetRipper.SourceGenerated.Classes.ClassID_1;
using AssetRipper.SourceGenerated.Classes.ClassID_74;

namespace AssetRipper.Export.Modules.Models.Characters.Clips;

/// <summary>
/// Counts the clips of a game that belong to no object.
/// </summary>
/// <remarks>
/// Scripts can give a clip to any object while the game runs. Nothing in the files says which object that is, so these clips are
/// in no model.
/// </remarks>
public static class UnplayedClips
{
	/// <summary>
	/// The number of clips that no Animator and no Animation component plays.
	/// </summary>
	/// <param name="assets">All assets of the game.</param>
	public static int Count(IEnumerable<IUnityObjectBase> assets)
	{
		HashSet<IAnimationClip> clips = [];
		HashSet<IAnimationClip> played = [];
		foreach (IUnityObjectBase asset in assets)
		{
			if (asset is IAnimationClip clip)
			{
				clips.Add(clip);
			}
			else if (asset is IGameObject gameObject)
			{
				played.UnionWith(PlayedClips.Find(gameObject).Select(playedClip => playedClip.Clip));
			}
		}
		return clips.Except(played).Count();
	}

	/// <summary>
	/// Writes the number to the log when there are such clips.
	/// </summary>
	/// <param name="assets">All assets of the game.</param>
	public static void Log(IEnumerable<IUnityObjectBase> assets)
	{
		try
		{
			int count = Count(assets);
			if (count > 0)
			{
				Logger.Info(LogCategory.Export, $"Animation clips that are in no GLB file, because no object of the game names them: {count}.");
			}
		}
		catch (Exception ex) when (ExportFailure.IsLimitedToOneCollection(ex))
		{
			Logger.Error(LogCategory.Export, "The animation clips without an object could not be counted.", ex);
		}
	}
}
