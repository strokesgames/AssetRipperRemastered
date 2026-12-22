using AssetRipper.SourceGenerated.Classes.ClassID_74;

namespace AssetRipper.Export.Modules.Models.Characters.Clips;

/// <summary>
/// A clip that a component of an object can play.
/// </summary>
/// <param name="Clip">The clip.</param>
/// <param name="IsForAnimator">Whether an Animator plays it, and not an Animation component.</param>
/// <param name="IsMirrored">
/// Whether a state swaps left and right. Unity does this only for humanoid clips and ignores the setting for all others.
/// </param>
internal readonly record struct PlayedClip(IAnimationClip Clip, bool IsForAnimator, bool IsMirrored = false)
{
	/// <summary>
	/// The name for the log.
	/// </summary>
	public string Name => IsMirrored ? $"{Clip.Name_C74} (mirrored)" : Clip.Name_C74.String;
}
