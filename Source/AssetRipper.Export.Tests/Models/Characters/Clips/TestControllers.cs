using AssetRipper.Assets;
using AssetRipper.SourceGenerated;
using AssetRipper.SourceGenerated.Classes.ClassID_111;
using AssetRipper.SourceGenerated.Classes.ClassID_221;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using AssetRipper.SourceGenerated.Classes.ClassID_74;
using AssetRipper.SourceGenerated.Classes.ClassID_91;
using AssetRipper.SourceGenerated.Classes.ClassID_93;
using AssetRipper.SourceGenerated.Classes.ClassID_95;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Subclasses.AnimationClipOverride;
using AssetRipper.SourceGenerated.Subclasses.BlendTreeConstant;
using AssetRipper.SourceGenerated.Subclasses.BlendTreeNodeConstant;
using AssetRipper.SourceGenerated.Subclasses.StateConstant;

namespace AssetRipper.Export.Tests.Models.Characters.Clips;

/// <summary>
/// Gives clips to the objects of a <see cref="ModelTestGame"/>.
/// </summary>
internal static class TestControllers
{
	extension(ModelTestGame game)
	{
		/// <summary>
		/// Adds an Animator with a controller that has one state for each clip.
		/// </summary>
		public IAnimator AddAnimator(ITransform transform, params IAnimationClip?[] clips)
		{
			IAnimatorController controller = game.CreateController(clips);
			for (int i = 0; i < clips.Length; i++)
			{
				controller.AddState([(i, false)]);
			}
			return game.AddAnimatorWithController(transform, controller);
		}

		/// <summary>
		/// Adds an Animator with a controller or an override controller.
		/// </summary>
		public IAnimator AddAnimatorWithController(ITransform transform, IUnityObjectBase controller)
		{
			IAnimator animator = ModelTestGame.AddComponent(transform, ClassIDType.Animator, game.Collection.CreateAnimator());
			animator.Controller_PPtr_RuntimeAnimatorController_5P = (IRuntimeAnimatorController)controller;
			return animator;
		}

		/// <summary>
		/// Adds an Animation component. The first clip is also the one that plays on its own.
		/// </summary>
		public IAnimation AddAnimation(ITransform transform, params IAnimationClip[] clips)
		{
			IAnimation animation = ModelTestGame.AddComponent(transform, ClassIDType.Animation, game.Collection.CreateAnimation());
			animation.AnimationsP.AddRange(clips);
			animation.AnimationP = clips[0];
			return animation;
		}

		/// <summary>
		/// Adds a controller with a list of clips but without states.
		/// </summary>
		public IAnimatorController CreateController(params IAnimationClip?[] clips)
		{
			IAnimatorController controller = game.Collection.CreateAnimatorController();
			controller.AnimationClipsP.AddRange(clips);
			controller.Controller.StateMachineArray.AddNew();
			return controller;
		}

		/// <summary>
		/// Adds a controller that replaces clips of another one. A replacement can be missing.
		/// </summary>
		public IAnimatorOverrideController CreateOverride(IUnityObjectBase? controller, params (IAnimationClip Original, IAnimationClip? Replacement)[] clips)
		{
			IAnimatorOverrideController result = game.Collection.CreateAnimatorOverrideController();
			result.ControllerP = (IRuntimeAnimatorController?)controller;
			foreach ((IAnimationClip original, IAnimationClip? replacement) in clips)
			{
				IAnimationClipOverride pair = result.Clips.AddNew();
				pair.OriginalClip.SetAsset(result.Collection, original);
				pair.OverrideClip.SetAsset(result.Collection, replacement);
			}
			return result;
		}
	}

	/// <summary>
	/// Adds a state with one clip, or with a blend tree when there are several.
	/// </summary>
	/// <param name="controller">The controller.</param>
	/// <param name="clips">The index of each clip in the list of the controller, and whether its node is mirrored.</param>
	public static IStateConstant AddState(this IAnimatorController controller, params (int Index, bool IsMirrored)[] clips)
	{
		IStateConstant state = controller.Controller.StateMachineArray[0].Data.StateConstantArray.AddNew().Data;
		IBlendTreeConstant tree = state.BlendTreeConstantArray.AddNew().Data;
		if (clips.Length > 1)
		{
			IBlendTreeNodeConstant root = tree.NodeArray.AddNew().Data;
			root.ClipID = uint.MaxValue;
			root.ChildIndices.AddRange(Enumerable.Range(1, clips.Length).Select(i => (uint)i));
		}
		foreach ((int index, bool isMirrored) in clips)
		{
			IBlendTreeNodeConstant node = tree.NodeArray.AddNew().Data;
			node.ClipID = (uint)index;
			node.Mirror = isMirrored;
		}
		return state;
	}
}
