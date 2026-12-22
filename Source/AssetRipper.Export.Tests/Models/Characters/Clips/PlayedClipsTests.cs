using AssetRipper.Export.Modules.Models.Characters.Clips;
using AssetRipper.SourceGenerated;
using AssetRipper.SourceGenerated.Classes.ClassID_111;
using AssetRipper.SourceGenerated.Classes.ClassID_221;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using AssetRipper.SourceGenerated.Classes.ClassID_74;
using AssetRipper.SourceGenerated.Classes.ClassID_91;
using AssetRipper.SourceGenerated.Classes.ClassID_93;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Extensions.Enums.AnimationClip;
using AssetRipper.SourceGenerated.Extensions.Enums.AnimationClip.GenericBinding;

namespace AssetRipper.Export.Tests.Models.Characters.Clips;

/// <summary>
/// The clips that belong to an object.
/// </summary>
internal class PlayedClipsTests
{
	[Test]
	public async Task TheClipsOfAControllerComeOnce()
	{
		ModelTestGame game = new();
		ITransform character = game.CreateObject("Character");
		IAnimationClip walk = CreateClip(game, "Walk");
		game.AddAnimator(character, walk, CreateClip(game, "Run"), null, walk);

		await Assert.That(Find(character)).IsEqualTo("Walk, Run");
	}

	[Test]
	public async Task AnObjectWithoutAControllerHasNoClips()
	{
		ModelTestGame game = new();
		ITransform still = game.CreateObject("Still");
		ITransform empty = game.CreateObject("Empty");
		ModelTestGame.AddComponent(empty, ClassIDType.Animator, game.Collection.CreateAnimator());
		ITransform withoutBase = game.CreateObject("WithoutBase");
		game.AddAnimatorWithController(withoutBase, game.CreateOverride(null, (CreateClip(game, "Walk"), CreateClip(game, "Run"))));

		using (Assert.Multiple())
		{
			await Assert.That(Find(still)).IsEmpty();
			await Assert.That(Find(empty)).IsEmpty();
			await Assert.That(Find(withoutBase)).IsEmpty();
		}
	}

	[Test]
	public async Task OverriddenClipsReplaceTheOriginal()
	{
		ModelTestGame game = new();
		ITransform character = game.CreateObject("Character");
		IAnimationClip walk = CreateClip(game, "Walk");
		IAnimationClip run = CreateClip(game, "Run");
		IAnimatorController controller = game.CreateController(walk, run);
		game.AddAnimatorWithController(character, game.CreateOverride(controller, (walk, CreateClip(game, "Limp")), (run, null)));

		await Assert.That(Find(character)).IsEqualTo("Limp, Run");
	}

	/// <summary>
	/// The outer controller can name the clip of the innermost controller, or the one that the inner override put there.
	/// </summary>
	[Test]
	public async Task TheOuterOverrideWins()
	{
		ModelTestGame game = new();
		ITransform character = game.CreateObject("Character");
		IAnimationClip[] originals = [CreateClip(game, "A"), CreateClip(game, "B"), CreateClip(game, "C"), CreateClip(game, "D")];
		IAnimationClip innerA = CreateClip(game, "Inner A");
		IAnimationClip innerB = CreateClip(game, "Inner B");
		IAnimatorOverrideController inner = game.CreateOverride(game.CreateController(originals), (originals[0], innerA), (originals[1], innerB), (originals[2], CreateClip(game, "Inner C")));
		game.AddAnimatorWithController(character, game.CreateOverride(inner, (originals[0], CreateClip(game, "Outer A")), (innerB, CreateClip(game, "Outer B"))));

		await Assert.That(Find(character)).IsEqualTo("Outer A, Outer B, Inner C, D");
	}

	[Test]
	public async Task OverridesInACircleEnd()
	{
		ModelTestGame game = new();
		ITransform character = game.CreateObject("Character");
		IAnimatorOverrideController first = game.CreateOverride(null);
		first.ControllerP = (IRuntimeAnimatorController)game.CreateOverride(first);
		game.AddAnimatorWithController(character, first);

		await Assert.That(Find(character)).IsEmpty();
	}

	/// <summary>
	/// Unity swaps left and right only for humanoid clips. All others play as they are.
	/// </summary>
	[Test]
	public async Task OnlyMirroredHumanoidClipsComeTwice()
	{
		ModelTestGame game = new();
		ITransform character = game.CreateObject("Character");
		string[] names = ["Plain", "State", "Node", "Both", "Parameter"];
		IAnimationClip[] humanoid = names.Select(name => CreateHumanoidClip(game, name)).ToArray();
		IAnimatorController controller = game.CreateController([.. humanoid, CreateClip(game, "Generic")]);
		controller.AddState((0, false));
		controller.AddState((1, false)).Mirror = true;
		controller.AddState((0, false), (2, true), (5, true));
		controller.AddState((3, true)).Mirror = true;
		controller.AddState((4, false)).MirrorParamID = 5;
		game.AddAnimatorWithController(character, controller);

		await Assert.That(Find(character)).IsEqualTo("Plain, State, State (mirrored), Node, Node (mirrored), Both, Parameter, Parameter (mirrored), Generic");
	}

	[Test]
	public async Task TheClipsOfAnAnimationComponentComeOnce()
	{
		ModelTestGame game = new();
		ITransform door = game.CreateObject("Door");
		IAnimation animation = game.AddAnimation(door, CreateClip(game, "Open"), CreateClip(game, "Close"));
		ITransform fan = game.CreateObject("Fan");
		IAnimation other = game.AddAnimation(fan, CreateClip(game, "Turn"));
		other.AnimationP = CreateClip(game, "Stop");

		using (Assert.Multiple())
		{
			await Assert.That(Find(door)).IsEqualTo("Open, Close");
			await Assert.That(Find(fan)).IsEqualTo("Turn, Stop");
			await Assert.That(PlayedClips.Find(door.GameObject_C4P!).Any(clip => clip.IsForAnimator)).IsFalse();
		}
	}

	private static string Find(ITransform transform) => string.Join(", ", PlayedClips.Find(transform.GameObject_C4P!).Select(clip => clip.Name));

	private static IAnimationClip CreateClip(ModelTestGame game, string name) => new TestClip(game, name, 1).Clip;

	private static IAnimationClip CreateHumanoidClip(ModelTestGame game, string name)
	{
		return new TestClip(game, name, 1).AddOther("", ClassIDType.Animator, (uint)HumanoidMuscleType.Muscles, (byte)BindingCustomType.AnimatorMuscle).Clip;
	}
}
