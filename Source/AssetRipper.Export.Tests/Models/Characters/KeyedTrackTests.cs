using AssetRipper.Export.Modules.Models.Characters;
using SharpGLTF.Animations;
using SharpGLTF.Scenes;
using SharpGLTF.Schema2;
using System.Numerics;

namespace AssetRipper.Export.Tests.Models.Characters;

/// <summary>
/// Finished keys on their way into a file.
/// </summary>
internal class KeyedTrackTests
{
	[Test]
	[Arguments(TrackInterpolation.Linear, AnimationInterpolationMode.LINEAR)]
	[Arguments(TrackInterpolation.Step, AnimationInterpolationMode.STEP)]
	public async Task KeysReachTheFileUnchanged(TrackInterpolation interpolation, AnimationInterpolationMode expected)
	{
		float[] times = [0, 1, MathF.BitDecrement(2), 2, 3];
		Vector3[] values = [new(1, 2, 3), new(4, 5, 6), new(7, 8, 9), new(-1, -2, -3), new(0.1f, 0.2f, 0.3f)];
		NodeBuilder node = new("Node");
		ModelTracks.SetScale(node, "Clip", new KeyedTrack<Vector3>(times, values, interpolation));

		IAnimationSampler<Vector3> sampler = WriteAndRead(node).LogicalAnimations.Single().Channels.Single().GetScaleSampler();

		(float Key, Vector3 Value)[] keys = sampler.GetLinearKeys().ToArray();
		using (Assert.Multiple())
		{
			await Assert.That(sampler.InterpolationMode).IsEqualTo(expected);
			await Assert.That(string.Join(' ', keys.Select(key => BitConverter.SingleToInt32Bits(key.Key)))).IsEqualTo(string.Join(' ', times.Select(BitConverter.SingleToInt32Bits)));
			await Assert.That(string.Join(' ', keys.Select(key => key.Value))).IsEqualTo(string.Join(' ', values));
		}
	}

	[Test]
	public async Task ValuesBetweenKeysFollowTheInterpolation()
	{
		KeyedTrack<Vector3> line = new([1, 2], [Vector3.Zero, new Vector3(4, 0, 0)]);
		KeyedTrack<Vector3> step = new([1, 2], [Vector3.Zero, new Vector3(4, 0, 0)], TrackInterpolation.Step);
		KeyedTrack<Quaternion> turn = new([0, 1], [Quaternion.Identity, Quaternion.CreateFromYawPitchRoll(1, 0, 0)]);
		KeyedTrack<ArraySegment<float>> weights = new([0, 1], [new float[] { 0, 1 }, new float[] { 1, 0 }]);

		using (Assert.Multiple())
		{
			await Assert.That(line.GetPoint(0).X).IsEqualTo(0);
			await Assert.That(line.GetPoint(1.25f).X).IsEqualTo(1);
			await Assert.That(line.GetPoint(2).X).IsEqualTo(4);
			await Assert.That(line.GetPoint(9).X).IsEqualTo(4);
			await Assert.That(step.GetPoint(1.99f).X).IsEqualTo(0);
			await Assert.That(step.GetPoint(2).X).IsEqualTo(4);
			await Assert.That(Quaternion.Dot(turn.GetPoint(0.5f), Quaternion.CreateFromYawPitchRoll(0.5f, 0, 0))).IsGreaterThan(0.99999f);
			await Assert.That(string.Join(' ', weights.GetPoint(0.25f))).IsEqualTo("0.25 0.75");
		}
	}

	[Test]
	public async Task ExtendingATrackOnlyAddsAKeyWhenItIsTooShort()
	{
		KeyedTrack<Vector3> track = new([0, 1], [Vector3.Zero, Vector3.One], TrackInterpolation.Step);

		KeyedTrack<Vector3> longer = track.ExtendTo(3);

		using (Assert.Multiple())
		{
			await Assert.That(track.ExtendTo(0.5f)).IsSameReferenceAs(track);
			await Assert.That(track.ExtendTo(1)).IsSameReferenceAs(track);
			await Assert.That(string.Join(' ', longer.Times)).IsEqualTo("0 1 3");
			await Assert.That(longer.Values[2]).IsEqualTo(Vector3.One);
			await Assert.That(longer.Interpolation).IsEqualTo(TrackInterpolation.Step);
		}
	}

	[Test]
	[Arguments(new float[] { })]
	[Arguments(new float[] { 1, 1 })]
	[Arguments(new float[] { 2, 1 })]
	[Arguments(new float[] { -1 })]
	[Arguments(new float[] { float.NaN })]
	[Arguments(new float[] { 0, float.PositiveInfinity })]
	public async Task InvalidTimesAreRefused(float[] times)
	{
		await Assert.That(() => new KeyedTrack<Vector3>(times, times.Select(_ => Vector3.One))).Throws<ArgumentException>();
	}

	/// <summary>
	/// One value like this in one clip would otherwise only be found when the whole file is put together.
	/// </summary>
	[Test]
	public async Task InvalidValuesAreRefused()
	{
		using (Assert.Multiple())
		{
			await Assert.That(() => new KeyedTrack<Vector3>([0, 1], [Vector3.One])).Throws<ArgumentException>();
			await Assert.That(() => KeyedTrack<Vector3>.Constant(new Vector3(0, float.NaN, 0))).Throws<ArgumentException>();
			await Assert.That(() => KeyedTrack<Quaternion>.Constant(new Quaternion(0, 0, 0, float.NegativeInfinity))).Throws<ArgumentException>();
			await Assert.That(() => KeyedTrack<ArraySegment<float>>.Constant(new float[] { 1, float.NaN })).Throws<ArgumentException>();
		}
	}

	internal static ModelRoot WriteAndRead(params NodeBuilder[] nodes)
	{
		SceneBuilder scene = new();
		foreach (NodeBuilder node in nodes)
		{
			scene.AddNode(node);
		}
		return WriteAndRead(scene);
	}

	internal static ModelRoot WriteAndRead(SceneBuilder scene)
	{
		using MemoryStream stream = new();
		scene.ToGltf2().WriteGLB(stream);
		return ModelRoot.ReadGLB(new MemoryStream(stream.ToArray()));
	}
}
