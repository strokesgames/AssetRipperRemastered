using AssetRipper.Export.Modules.Models.Characters;
using System.Numerics;

namespace AssetRipper.Export.Tests.Models.Characters;

/// <summary>
/// Tracks that are made from keys and steps.
/// </summary>
internal class KeyedTrackBuilderTests
{
	/// <summary>
	/// Blender joins keys that are 0.01 frames or less apart.
	/// </summary>
	private const float BlenderJoinDistance = 0.01f / 24;

	[Test]
	[Arguments(0.3f)]
	[Arguments(7.3f)]
	[Arguments(1200.1f)]
	public async Task StepsKeepADistanceThatBlenderKeeps(float time)
	{
		KeyedTrackBuilder<Vector3> builder = new();
		builder.AddKey(0, Vector3.Zero);
		builder.AddKey(0.1f, Vector3.One);
		builder.AddStep(time, Vector3.One, new Vector3(5, 5, 5));

		KeyedTrack<Vector3> track = builder.Build();

		using (Assert.Multiple())
		{
			await Assert.That(track.Interpolation).IsEqualTo(TrackInterpolation.Linear);
			await Assert.That(track.Count).IsEqualTo(4);
			await Assert.That(track.Times[3]).IsEqualTo(time);
			await Assert.That(track.Times[3] - track.Times[2]).IsGreaterThan(2 * BlenderJoinDistance);
			await Assert.That(track.Times[3] - track.Times[2]).IsLessThan(2 * KeyedTrackBuilder<Vector3>.StepWidth);
			await Assert.That(track.Values[2]).IsEqualTo(Vector3.One);
			await Assert.That(track.Values[3]).IsEqualTo(new Vector3(5, 5, 5));
		}
	}

	[Test]
	public async Task ATrackWithOnlyStepsIsWrittenAsSteps()
	{
		KeyedTrackBuilder<Vector3> builder = new();
		builder.AddKey(0, Vector3.Zero);
		builder.AddStep(0.3f, Vector3.Zero, Vector3.One);
		builder.AddKey(0.5f, Vector3.One);
		builder.AddStep(0.7f, Vector3.One, Vector3.Zero);
		builder.AddKey(1, Vector3.Zero);

		KeyedTrack<Vector3> track = builder.Build();

		using (Assert.Multiple())
		{
			await Assert.That(track.Interpolation).IsEqualTo(TrackInterpolation.Step);
			await Assert.That(string.Join(' ', track.Times)).IsEqualTo("0 0.3 0.7 1").Because("a key that changes nothing is not needed, except at the end");
			await Assert.That(string.Join(' ', track.Values.Select(value => value.X))).IsEqualTo("0 1 0 0");
		}
	}

	[Test]
	public async Task ATrackWithoutStepsIsWrittenAsLines()
	{
		KeyedTrackBuilder<Vector3> moving = new();
		moving.AddKey(0, Vector3.Zero);
		moving.AddKey(1, Vector3.One);
		KeyedTrackBuilder<Vector3> resting = new();
		resting.AddKey(0, Vector3.One);
		resting.AddKey(1, Vector3.One);

		using (Assert.Multiple())
		{
			await Assert.That(moving.Build().Interpolation).IsEqualTo(TrackInterpolation.Linear);
			await Assert.That(resting.Build().Interpolation).IsEqualTo(TrackInterpolation.Linear);
			await Assert.That(resting.Build().Count).IsEqualTo(2);
		}
	}

	[Test]
	public async Task TheHoldKeyIsOnTheLineBeforeTheStep()
	{
		KeyedTrackBuilder<Vector3> builder = new();
		builder.AddKey(0, Vector3.Zero);
		builder.AddStep(0.01f, new Vector3(10, 0, 0), new Vector3(50, 0, 0));

		KeyedTrack<Vector3> track = builder.Build();

		using (Assert.Multiple())
		{
			await Assert.That(track.Count).IsEqualTo(3);
			await Assert.That(track.Values[1].X).IsEqualTo(9).Within(0.0001f).Because("9 ms of 10 have passed");
		}
	}

	[Test]
	public async Task AStepRightAfterAKeyHasNoHoldKey()
	{
		KeyedTrackBuilder<Vector3> builder = new();
		builder.AddKey(0, Vector3.Zero);
		builder.AddKey(0.5f, Vector3.One);
		builder.AddStep(0.5008f, Vector3.One, Vector3.Zero);

		await Assert.That(string.Join(' ', builder.Build().Times)).IsEqualTo("0 0.5 0.5008").Because("a hold key would come before the key at 0.5");
	}

	[Test]
	public async Task AStepFarFromTheStartKeepsItsHoldKey()
	{
		const float time = 40000;
		KeyedTrackBuilder<Vector3> builder = new();
		builder.AddKey(0, Vector3.Zero);
		builder.AddKey(1, Vector3.One);
		builder.AddStep(time, Vector3.One, Vector3.Zero);

		KeyedTrack<Vector3> track = builder.Build();

		using (Assert.Multiple())
		{
			await Assert.That(time - KeyedTrackBuilder<Vector3>.StepWidth).IsEqualTo(time).Because("the numbers are further apart than the width");
			await Assert.That(track.Count).IsEqualTo(4);
			await Assert.That(track.Times[2]).IsEqualTo(MathF.BitDecrement(time));
		}
	}

	[Test]
	public async Task TheFirstKeyIgnoresWhatWasBefore()
	{
		KeyedTrackBuilder<Vector3> builder = new();
		builder.AddStep(0, Vector3.One, Vector3.Zero);
		builder.AddKey(1, Vector3.One);

		KeyedTrack<Vector3> track = builder.Build();

		using (Assert.Multiple())
		{
			await Assert.That(track.Count).IsEqualTo(2);
			await Assert.That(track.Values[0]).IsEqualTo(Vector3.Zero);
		}
	}

	[Test]
	public async Task RotationsStayOnTheSameHalfOfTheSphere()
	{
		Quaternion quarter = Quaternion.CreateFromYawPitchRoll(MathF.PI / 2, 0, 0);
		Quaternion half = Quaternion.CreateFromYawPitchRoll(MathF.PI, 0, 0);
		KeyedTrackBuilder<Quaternion> lines = new();
		lines.AddKey(0, Quaternion.Identity);
		lines.AddKey(1, Quaternion.Negate(quarter));
		lines.AddKey(2, half);
		KeyedTrackBuilder<Quaternion> steps = new();
		steps.AddKey(0, quarter);
		steps.AddStep(1, Quaternion.Negate(quarter), Quaternion.Identity);

		KeyedTrack<Quaternion> track = lines.Build();

		using (Assert.Multiple())
		{
			await Assert.That(track.Values[1]).IsEqualTo(quarter);
			await Assert.That(Quaternion.Dot(track.Values[1], track.Values[2])).IsGreaterThan(0);
			await Assert.That(steps.Build().Interpolation).IsEqualTo(TrackInterpolation.Step).Because("a quaternion and its negative are the same rotation");
		}
	}

	[Test]
	public async Task KeysInTheWrongOrderAreRefused()
	{
		KeyedTrackBuilder<Vector3> builder = new();
		builder.AddKey(1, Vector3.Zero);

		using (Assert.Multiple())
		{
			await Assert.That(() => builder.AddKey(1, Vector3.One)).Throws<ArgumentException>();
			await Assert.That(() => new KeyedTrackBuilder<Vector3>().Build()).Throws<ArgumentException>();
		}
	}
}
