using AssetRipper.SourceGenerated.Classes.ClassID_1;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using AssetRipper.SourceGenerated.Classes.ClassID_95;
using AssetRipper.SourceGenerated.Extensions;

namespace AssetRipper.Export.Modules.Models.Characters.Clips;

/// <summary>
/// Makes the keys of all clips for the animated objects of one file.
/// </summary>
/// <param name="model">The file, with every node and renderer that it will have.</param>
internal sealed class AnimatedObjects(CharacterModel model)
{
	/// <summary>
	/// The reason for a character that stands still, as the end of a sentence that starts with "because".
	/// </summary>
	public const string NothingVisibleReason = "the clips move no visible mesh";

	private readonly ClipSampler sampler = new(new ClipReader());
	private readonly VisibleMeshes visibleMeshes = new(model);

	/// <summary>
	/// Samples every clip that an object can play. What is missing in the file is added to the report of the model.
	/// </summary>
	/// <param name="animatedObject">An object of the file. Most objects have no clips.</param>
	/// <returns>The clips, each with a track for everything that any of them moves.</returns>
	public IReadOnlyList<SampledClip> Sample(ITransform animatedObject)
	{
		IGameObject? gameObject = animatedObject.GameObject_C4P;
		IReadOnlyList<PlayedClip> playedClips = gameObject is null ? [] : PlayedClips.Find(gameObject);
		if (gameObject is null || playedClips.Count == 0)
		{
			return [];
		}

		ClipTargets targets = new(animatedObject, model);
		bool hasRootMotion = gameObject.TryGetComponent(out IAnimator? animator) && animator.ApplyRootMotion;
		List<SampledClip> clips = [];
		foreach (PlayedClip played in playedClips)
		{
			if (sampler.TrySample(played, targets, hasRootMotion, out SampledClip? clip, out string? reason))
			{
				clips.Add(clip);
			}
			else
			{
				model.Report.Add(CharacterFinding.LeftOutClip, played.Name, reason);
			}
		}

		if (clips.Count > 0 && !visibleMeshes.AreMovedBy(clips))
		{
			model.Report.Add(CharacterFinding.StillCharacter, gameObject.Name.String, NothingVisibleReason);
		}
		return CompleteClips.Create(clips, model);
	}
}
