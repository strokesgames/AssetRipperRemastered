using AssetRipper.Import.Logging;
using AssetRipper.SourceGenerated.Classes.ClassID_74;
using AssetRipper.SourceGenerated.Extensions;

namespace AssetRipper.Export.Modules.Models.Characters.Clips;

/// <summary>
/// Reads the curves of clips, each clip once.
/// </summary>
internal sealed class ClipReader
{
	/// <summary>
	/// The reasons for a clip that is not read, as the end of a sentence that starts with "because".
	/// </summary>
	public const string DamagedReason = "the data is damaged";
	public const string HumanoidReason = "humanoid clips are not supported";
	public const string NoCurvesReason = "there are no curves";
	public const string NotForAnimationReason = "an Animation component only plays legacy clips";
	public const string NotForAnimatorReason = "an Animator does not play legacy clips";
	public const string OldVersionReason = "clips from before Unity 4.3 are not supported";
	public const string OtherPropertiesReason = "a GLB file cannot hold the changed properties";

	private readonly Dictionary<IAnimationClip, (ClipCurves? Curves, string? Reason)> cache = new();

	/// <param name="played">The clip and the kind of component that plays it.</param>
	/// <param name="curves">The curves, of which there is at least one.</param>
	/// <param name="reason">Why there are no curves.</param>
	public bool TryRead(PlayedClip played, [NotNullWhen(true)] out ClipCurves? curves, [NotNullWhen(false)] out string? reason)
	{
		if (played.Clip.GetLegacy() == played.IsForAnimator)
		{
			curves = null;
			reason = played.IsForAnimator ? NotForAnimatorReason : NotForAnimationReason;
			return false;
		}
		return TryRead(played.Clip, out curves, out reason);
	}

	/// <param name="clip">The clip.</param>
	/// <param name="curves">The curves, of which there is at least one.</param>
	/// <param name="reason">Why there are no curves.</param>
	public bool TryRead(IAnimationClip clip, [NotNullWhen(true)] out ClipCurves? curves, [NotNullWhen(false)] out string? reason)
	{
		if (!cache.TryGetValue(clip, out (ClipCurves? Curves, string? Reason) result))
		{
			result = Read(clip);
			cache.Add(clip, result);
		}
		(curves, reason) = result;
		return curves is not null;
	}

	private static (ClipCurves?, string?) Read(IAnimationClip clip)
	{
		bool isLegacy = clip.GetLegacy();
		if (!isLegacy && !clip.Has_ClipBindingConstant_C74())
		{
			return (null, OldVersionReason);
		}
		if (!isLegacy && MuscleClipReader.IsHumanoid(clip))
		{
			return (null, HumanoidReason);
		}

		try
		{
			ClipCurves curves = isLegacy ? LegacyClipReader.Read(clip) : MuscleClipReader.Read(clip);
			if (curves.Transforms.Count + curves.BlendShapes.Count > 0)
			{
				return (curves, null);
			}
			bool hasCurves = isLegacy ? clip.FloatCurves_C74.Count > 0 : clip.ClipBindingConstant_C74!.GenericBindings.Count > 0;
			return (null, hasCurves ? OtherPropertiesReason : NoCurvesReason);
		}
		catch (Exception ex) when (ExportFailure.IsLimitedToOneCollection(ex))
		{
			Logger.Error(LogCategory.Export, $"The curves of the clip '{clip.Name_C74}' could not be read.", ex);
			return (null, DamagedReason);
		}
	}
}
