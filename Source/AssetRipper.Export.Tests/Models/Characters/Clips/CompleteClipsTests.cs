using AssetRipper.Export.Modules.Models.Characters;
using AssetRipper.Export.Modules.Models.Characters.Clips;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using AssetRipper.SourceGenerated.Classes.ClassID_74;
using AssetRipper.SourceGenerated.Extensions;
using SharpGLTF.Scenes;
using System.Numerics;

namespace AssetRipper.Export.Tests.Models.Characters.Clips;

/// <summary>
/// Clips of one object that have keys for the same things.
/// </summary>
internal class CompleteClipsTests
{
	private static readonly KeyedTrack<Vector3> Movement = new([0, 1], [Vector3.Zero, Vector3.One]);
	private static readonly KeyedTrack<Quaternion> Turn = new([0, 1], [Quaternion.Identity, new Quaternion(1, 0, 0, 0)]);

	[Test]
	public async Task EveryClipKeysEveryMovedNode()
	{
		ModelTestGame game = new();
		Quaternion rotation = Quaternion.Normalize(new Quaternion(1, 2, 3, 4));
		ITransform root = game.CreateObject("Character");
		ITransform hips = game.CreateObject("Hips", root, new Vector3(1, 2, 3), rotation, new Vector3(4, 5, 6));
		ITransform spine = game.CreateObject("Spine", hips, new Vector3(7, 8, 9));
		IAnimationClip clip = game.Collection.CreateAnimationClip();
		SampledClip[] clips =
		[
			new(clip, 1, [new SampledTransform(hips, Movement, null, null)], []),
			new(clip, 1, [new SampledTransform(spine, null, null, Movement), new SampledTransform(hips, null, Turn, null)], []),
			new(clip, 0, [new SampledTransform(hips, null, null, Movement)], []),
		];

		IReadOnlyList<SampledClip> complete = CompleteClips.Create(clips, game.CreateModel(root));

		using (Assert.Multiple())
		{
			await Assert.That(string.Join(' ', complete.Select(completed => completed.Transforms.Count))).IsEqualTo("2 2 2");
			await Assert.That(complete.All(completed => completed.Transforms[0].Target == hips && completed.Transforms[1].Target == spine)).IsTrue();
			await Assert.That(complete[0].Transforms[0].Position).IsSameReferenceAs(Movement);
			await Assert.That(complete[1].Transforms[0].Rotation).IsSameReferenceAs(Turn);
			await Assert.That(complete[2].Transforms[0].Scale).IsSameReferenceAs(Movement);
			await Assert.That(complete[1].Transforms[1].Scale).IsSameReferenceAs(Movement);

			SampledTransform rest = complete[2].Transforms[0];
			await Assert.That(rest.Position!.Count).IsEqualTo(1);
			await Assert.That(rest.Position.Values[0]).IsEqualTo(new Vector3(1, 2, 3));
			await Assert.That(RotationTolerance.GetAngle(rest.Rotation!.Values.Single(), rotation)).IsLessThan(1e-3f);
			await Assert.That(complete[0].Transforms[0].Scale!.Values.Single()).IsEqualTo(new Vector3(4, 5, 6));
			await Assert.That(complete[0].Transforms[1].Position).IsNull().Because("no clip moves it");
		}
	}

	[Test]
	public async Task EveryClipKeysEveryMovedBlendShape()
	{
		ModelTestGame game = new();
		ITransform root = game.CreateObject("Character");
		ITransform face = game.CreateObject("Face", root);
		CharacterModel model = game.CreateModel(root);
		CharacterRenderer renderer = game.AddRenderer(model, face, new BlendShapeLayout([new BlendShapeChannel("Smile", 1, [100]), new BlendShapeChannel("Blink", 2, [50])]), false);
		renderer.Renderer.BlendShapeWeights.AddRange([20, 25]);
		IAnimationClip clip = game.Collection.CreateAnimationClip();
		SampledBlendShapes smile = new(renderer, new KeyedTrack<ArraySegment<float>>([0, 1], [new float[] { 0, 0.5f }, new float[] { 1, 0.5f }]));
		SampledClip[] clips = [new(clip, 1, [], [smile]), new(clip, 1, [new SampledTransform(root, Movement, null, null)], [])];

		IReadOnlyList<SampledClip> complete = CompleteClips.Create(clips, model);

		using (Assert.Multiple())
		{
			await Assert.That(complete[0].BlendShapes.Single()).IsSameReferenceAs(smile);
			await Assert.That(complete[1].BlendShapes.Single().Target).IsSameReferenceAs(renderer);
			await Assert.That(string.Join(' ', complete[1].BlendShapes[0].Weights.Values.Single())).IsEqualTo("0.2 0.5");
			await Assert.That(complete[0].Transforms.Single().Position!.Values.Single()).IsEqualTo(Vector3.Zero);
		}
	}

	/// <summary>
	/// The root of a prefab stands at the origin in the file, wherever it stands in the game.
	/// </summary>
	[Test]
	public async Task TheRestPoseIsThatOfTheFile()
	{
		ModelTestGame game = new();
		ITransform root = game.CreateObject("Character", null, new Vector3(100, 0, 0));
		CharacterModel model = game.CreateModel(root);
		model.TryGetNode(root, out NodeBuilder? node);
		node!.LocalTransform = node.LocalTransform.WithTranslation(new Vector3(-1, 2, 3));
		IAnimationClip clip = game.Collection.CreateAnimationClip();
		SampledClip[] clips =
		[
			new(clip, 1, [new SampledTransform(root, Movement, null, null)], []),
			new(clip, 1, [new SampledTransform(root, null, Turn, null)], []),
		];

		IReadOnlyList<SampledClip> complete = CompleteClips.Create(clips, model);

		await Assert.That(complete[1].Transforms[0].Position!.Values.Single()).IsEqualTo(new Vector3(1, 2, 3)).Because("the file mirrors the x axis");
	}

	[Test]
	public async Task OneClipNeedsNothingElse()
	{
		ModelTestGame game = new();
		ITransform root = game.CreateObject("Character");
		SampledClip[] clips = [new(game.Collection.CreateAnimationClip(), 1, [new SampledTransform(root, Movement, null, null)], [])];

		await Assert.That(CompleteClips.Create(clips, game.CreateModel(root))[0]).IsSameReferenceAs(clips[0]);
	}
}
