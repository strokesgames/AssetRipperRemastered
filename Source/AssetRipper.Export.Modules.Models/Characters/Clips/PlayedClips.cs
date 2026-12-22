using AssetRipper.Assets;
using AssetRipper.SourceGenerated.Classes.ClassID_1;
using AssetRipper.SourceGenerated.Classes.ClassID_111;
using AssetRipper.SourceGenerated.Classes.ClassID_221;
using AssetRipper.SourceGenerated.Classes.ClassID_74;
using AssetRipper.SourceGenerated.Classes.ClassID_91;
using AssetRipper.SourceGenerated.Classes.ClassID_95;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Subclasses.AnimationClipOverride;
using AssetRipper.SourceGenerated.Subclasses.BlendTreeNodeConstant;
using AssetRipper.SourceGenerated.Subclasses.LeafInfoConstant;
using AssetRipper.SourceGenerated.Subclasses.StateConstant;

namespace AssetRipper.Export.Modules.Models.Characters.Clips;

/// <summary>
/// Finds the clips that belong to an object, through its Animator or Animation component.
/// </summary>
internal static class PlayedClips
{
	/// <summary>
	/// The clips of an object in the order in which its controller or component lists them, each one once.
	/// </summary>
	/// <remarks>
	/// The list of a controller has the clips of all layers, states and blend trees.
	/// </remarks>
	public static IReadOnlyList<PlayedClip> Find(IGameObject gameObject)
	{
		List<PlayedClip> result = [];
		if (gameObject.TryGetComponent(out IAnimator? animator))
		{
			result.AddRange(FindInController(GetController(animator)));
		}
		if (gameObject.TryGetComponent(out IAnimation? animation))
		{
			result.AddRange(animation.AnimationsP.Append(animation.AnimationP).WhereNotNull().Select(clip => new PlayedClip(clip, false)));
		}
		return result.Distinct().ToArray();
	}

	private static IUnityObjectBase? GetController(IAnimator animator)
	{
		if (animator.Has_Controller_PPtr_RuntimeAnimatorController_5())
		{
			return animator.Controller_PPtr_RuntimeAnimatorController_5P;
		}
		else if (animator.Has_Controller_PPtr_RuntimeAnimatorController_4_3())
		{
			return animator.Controller_PPtr_RuntimeAnimatorController_4_3P;
		}
		else
		{
			return animator.Controller_PPtr_AnimatorController_4P;
		}
	}

	private static IEnumerable<PlayedClip> FindInController(IUnityObjectBase? controller)
	{
		// An override controller only replaces clips of another controller, which can be an override controller itself.
		List<IAnimatorOverrideController> overrideControllers = [];
		while (controller is IAnimatorOverrideController overrideController && !overrideControllers.Contains(overrideController))
		{
			overrideControllers.Add(overrideController);
			controller = overrideController.ControllerP;
		}
		if (controller is not IAnimatorController animatorController)
		{
			yield break;
		}

		overrideControllers.Reverse();
		Dictionary<IAnimationClip, IAnimationClip>[] replacements = overrideControllers.Select(GetReplacements).ToArray();
		HashSet<IAnimationClip>? mirroredClips = null;
		foreach (IAnimationClip original in animatorController.AnimationClipsP.WhereNotNull())
		{
			IAnimationClip clip = Replace(original, replacements);
			yield return new PlayedClip(clip, true);
			if (clip.Has_ClipBindingConstant_C74() && MuscleClipReader.IsHumanoid(clip) && (mirroredClips ??= FindMirroredClips(animatorController)).Contains(original))
			{
				yield return new PlayedClip(clip, true, true);
			}
		}
	}

	private static Dictionary<IAnimationClip, IAnimationClip> GetReplacements(IAnimatorOverrideController controller)
	{
		Dictionary<IAnimationClip, IAnimationClip> result = new();
		foreach (IAnimationClipOverride pair in controller.Clips)
		{
			// A clip without a replacement is listed as well.
			if (pair.OriginalClip.TryGetAsset(controller.Collection, out IAnimationClip? original)
				&& pair.OverrideClip.TryGetAsset(controller.Collection, out IAnimationClip? replacement))
			{
				result.TryAdd(original, replacement);
			}
		}
		return result;
	}

	/// <param name="original">A clip of the innermost controller.</param>
	/// <param name="replacements">The replacements of each override controller, from the innermost to the outermost one.</param>
	private static IAnimationClip Replace(IAnimationClip original, IReadOnlyList<Dictionary<IAnimationClip, IAnimationClip>> replacements)
	{
		IAnimationClip result = original;
		foreach (Dictionary<IAnimationClip, IAnimationClip> pairs in replacements)
		{
			// An outer controller can name the clip of the innermost controller or the one that already replaced it.
			result = pairs.GetValueOrDefault(original) ?? pairs.GetValueOrDefault(result) ?? result;
		}
		return result;
	}

	/// <summary>
	/// Finds the clips that a state or a child of a blend tree can play with left and right swapped.
	/// </summary>
	private static HashSet<IAnimationClip> FindMirroredClips(IAnimatorController controller)
	{
		HashSet<IAnimationClip> result = [];
		foreach (IStateConstant state in controller.Controller.StateMachineArray.SelectMany(machine => machine.Data.StateConstantArray).Select(state => state.Data))
		{
			bool isDecidedByParameter = state.Has_MirrorParamID() && state.MirrorParamID != 0;
			bool isStateMirrored = state.Has_Mirror() && state.Mirror;
			// A state has one tree for each layer that is synchronized with its own layer. A single clip is a tree with one node.
			IEnumerable<IBlendTreeNodeConstant> nodes = state.BlendTreeConstantArray.SelectMany(tree => tree.Data.NodeArray).Select(node => node.Data);
			foreach (IBlendTreeNodeConstant node in nodes.Where(node => !node.IsBlendTree()))
			{
				bool isNodeMirrored = node.Has_Mirror() && node.Mirror;
				if ((isDecidedByParameter || isStateMirrored != isNodeMirrored) && TryGetClip(controller, state, node, out IAnimationClip? clip))
				{
					result.Add(clip);
				}
			}
		}
		return result;
	}

	private static bool TryGetClip(IAnimatorController controller, IStateConstant state, IBlendTreeNodeConstant node, [NotNullWhen(true)] out IAnimationClip? clip)
	{
		long index = node.ClipID;
		if (state.Has_LeafInfoArray())
		{
			// Old versions number the clips of each state, and say where the numbers of a tree start in the list of all clips.
			LeafInfoConstant? leafInfo = state.LeafInfoArray.FirstOrDefault(info => info.IDArray.Contains(node.ClipID));
			index = leafInfo is null ? -1 : (long)leafInfo.IndexOffset + leafInfo.IDArray.IndexOf(node.ClipID);
		}
		clip = index >= 0 && index < controller.AnimationClipsP.Count ? controller.AnimationClipsP[(int)index] : null;
		return clip is not null;
	}
}
