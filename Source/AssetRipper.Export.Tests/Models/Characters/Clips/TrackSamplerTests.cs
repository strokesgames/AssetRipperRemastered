using AssetRipper.Export.Modules.Models.Characters;
using AssetRipper.Export.Modules.Models.Characters.Clips;
using AssetRipper.SourceGenerated.Enums;
using System.Numerics;

namespace AssetRipper.Export.Tests.Models.Characters.Clips;

/// <summary>
/// Keys that are found for exact curves.
/// </summary>
internal class TrackSamplerTests
{
	private const int CaseCount = 150;

	/// <summary>
	/// The number of places that are compared between two keys.
	/// </summary>
	private const int CheckCount = 23;

	private static readonly VectorTolerance PositionTolerance = VectorTolerance.CreateForPosition(1, 1);

	[Test]
	[Arguments(false)]
	[Arguments(true)]
	public async Task SampledPositionsStayWithinTheErrorLimit(bool hasSteps)
	{
		RandomCurves random = new(10);
		float worst = 0;
		for (int i = 0; i < CaseCount; i++)
		{
			float length = random.Next(0.2f, 3);
			VectorCurve curve = new(random.Create(3, length, 0.2f, hasSteps));

			KeyedTrack<Vector3> track = TrackSampler.Sample(curve, length, PositionTolerance);

			worst = Math.Max(worst, GetLargestError(curve, track, length, (from, to, amount, exact) => Vector3.Distance(Vector3.Lerp(from, to, amount), exact)));
		}

		await Assert.That(worst).IsLessThanOrEqualTo(PositionTolerance.Limit);
	}

	/// <summary>
	/// Many games have a key for each frame of a nearly still object. One line then replaces many keys, and its error can be largest
	/// between the places that the sampler compares.
	/// </summary>
	[Test]
	public async Task TheErrorIsAlsoSmallBetweenTheComparedPlaces()
	{
		const int frameCount = 24;
		const float size = VectorTolerance.PositionLimit;
		RandomCurves random = new(50);
		float worst = 0;
		int keyCount = 0;
		for (int i = 0; i < 10 * CaseCount; i++)
		{
			LegacyKey[] keys = Enumerable.Range(0, frameCount + 1).Select(frame =>
			{
				float slope = random.Next(-5, 5) * size * frameCount;
				return new LegacyKey((float)frame / frameCount, random.Next(-size, size), slope, slope);
			}).ToArray();
			VectorCurve curve = new([LegacyKey.CreateCurve(keys, true), ScalarCurve.Constant(0), ScalarCurve.Constant(0)]);

			KeyedTrack<Vector3> track = TrackSampler.Sample(curve, 1, PositionTolerance);

			keyCount += track.Count;
			worst = Math.Max(worst, GetLargestError(curve, track, 1, (from, to, amount, exact) => Vector3.Distance(Vector3.Lerp(from, to, amount), exact)));
		}

		using (Assert.Multiple())
		{
			await Assert.That(worst).IsLessThanOrEqualTo(PositionTolerance.Limit);
			await Assert.That(keyCount).IsLessThan(10 * CaseCount * frameCount).Because("the test needs lines across several keys");
		}
	}

	/// <summary>
	/// glTF turns along the sphere, and Blender along the straight line between the quaternions.
	/// </summary>
	[Test]
	[Arguments(false, false)]
	[Arguments(false, true)]
	[Arguments(true, false)]
	[Arguments(true, true)]
	public async Task SampledRotationsStayWithinTheErrorLimitForBothWaysOfTurning(bool isEuler, bool hasSteps)
	{
		RandomCurves random = new(20);
		float worst = 0;
		for (int i = 0; i < CaseCount; i++)
		{
			float length = random.Next(0.2f, 3);
			ValueCurve<Quaternion> curve = isEuler
				? new EulerCurve(random.Create(3, length, 100, hasSteps), RotationOrder.OrderZXY)
				: new RotationCurve([.. random.Create(3, length, 0.5f, hasSteps), ScalarCurve.Constant(1)]);

			KeyedTrack<Quaternion> track = TrackSampler.Sample(curve, length, RotationTolerance.Default);

			worst = Math.Max(worst, GetLargestError(curve, track, length, (from, to, amount, exact) => Math.Max(
				RotationTolerance.GetAngle(Quaternion.Slerp(from, to, amount), exact),
				RotationTolerance.GetAngle(Quaternion.Lerp(from, to, amount), exact))));
		}

		await Assert.That(worst).IsLessThanOrEqualTo(RotationTolerance.Default.Limit);
	}

	[Test]
	public async Task SampledWeightsStayWithinTheErrorLimit()
	{
		RandomCurves random = new(30);
		BlendShapeLayout layout = new([new BlendShapeChannel("Smile", 1, [100]), new BlendShapeChannel("Stretch", 2, [20, 45, 100])]);
		float worst = 0;
		for (int i = 0; i < CaseCount; i++)
		{
			float length = random.Next(0.2f, 3);
			ScalarCurve[] sliders = random.Create(2, length, 100, true);
			BlendShapeWeightsCurve curve = new(layout, new float[4], new Dictionary<int, ScalarCurve> { [0] = sliders[0], [1] = sliders[1] });

			KeyedTrack<ArraySegment<float>> track = TrackSampler.Sample(curve, length, WeightsTolerance.Default);

			worst = Math.Max(worst, GetLargestError(curve, track, length, (from, to, amount, exact) => Enumerable.Range(0, 4).Max(target => Math.Abs(float.Lerp(from[target], to[target], amount) - exact[target]))));
		}

		await Assert.That(worst).IsLessThanOrEqualTo(WeightsTolerance.Default.Limit);
	}

	/// <summary>
	/// The last digit of a large number is coarser than the limit. When the limit is smaller than that, a curve gets a key for almost
	/// every millisecond.
	/// </summary>
	[Test]
	[Arguments(10000f)]
	[Arguments(100000f)]
	public async Task LargeNumbersNeedNoMoreKeysThanSmallerOnes(float size)
	{
		static int GetKeyCount(float size)
		{
			ScalarCurve growth = LegacyKey.CreateCurve([new LegacyKey(0, 1, 0, 0), new LegacyKey(10, size, 0, 0)], true);
			VectorCurve curve = new([growth, ScalarCurve.Constant(1), ScalarCurve.Constant(1)]);
			return TrackSampler.Sample(curve, 10, VectorTolerance.CreateForScale(size)).Count;
		}

		await Assert.That(GetKeyCount(size)).IsBetween(GetKeyCount(1000) / 2, GetKeyCount(1000) * 3);
	}

	/// <summary>
	/// These numbers are in the documentation. The errors of all bones of an arm add up, so they have to be this small.
	/// </summary>
	[Test]
	public async Task TheLimitsAreSmall()
	{
		using (Assert.Multiple())
		{
			await Assert.That(VectorTolerance.CreateForPosition(1, 1).Limit).IsEqualTo(0.0002f);
			await Assert.That(VectorTolerance.CreateForPosition(1, 399).Limit).IsEqualTo(0.0002f).Because("a float can hold such a number much more exactly");
			await Assert.That(RotationTolerance.Default.Limit).IsEqualTo(0.05f);
			await Assert.That(VectorTolerance.CreateForScale(1).Limit).IsEqualTo(0.0005f);
			await Assert.That(VectorTolerance.CreateForScale(100).Limit).IsEqualTo(0.0005f);
			await Assert.That(VectorTolerance.CreateForScale(0.01f).Limit).IsEqualTo(0.000005f).Within(1e-9f);
			await Assert.That(VectorTolerance.CreateForScale(0).Limit).IsGreaterThan(0).Because("no number of keys would be enough");
			await Assert.That(WeightsTolerance.Default.Limit).IsEqualTo(0.001f);
		}
	}

	[Test]
	public async Task NoTwoKeysAreFurtherApartThan45Degrees()
	{
		RandomCurves random = new(40);
		float worst = 0;
		for (int i = 0; i < CaseCount; i++)
		{
			// Each angle rises or falls evenly by up to three turns. Around one axis, one line would be exact for the first way of turning.
			float[] ends = [random.Next(-1000, 1000), i % 2 == 0 ? 0 : random.Next(-1000, 1000), 0];
			EulerCurve curve = new(ends.Select(end => Line(0, end)).ToArray(), RotationOrder.OrderZXY);

			KeyedTrack<Quaternion> track = TrackSampler.Sample(curve, 1, RotationTolerance.Default);

			worst = Math.Max(worst, Enumerable.Range(1, track.Count - 1).Max(key => RotationTolerance.GetAngle(track.Values[key - 1], track.Values[key])));
		}

		using (Assert.Multiple())
		{
			await Assert.That(worst).IsLessThanOrEqualTo(45);
			await Assert.That(worst).IsGreaterThan(30).Because("more keys than needed make the file larger");
		}
	}

	/// <summary>
	/// A turn at an even speed is exact for glTF with any keys. Blender turns faster in the middle of two keys, so it needs more.
	/// </summary>
	[Test]
	public async Task AnEvenTurnIsGoodForBothWaysOfTurning()
	{
		EulerCurve curve = new([ScalarCurve.Constant(0), Line(0, 90), ScalarCurve.Constant(0)], RotationOrder.OrderZXY);

		KeyedTrack<Quaternion> track = TrackSampler.Sample(curve, 1, RotationTolerance.Default);

		float worst = GetLargestError(curve, track, 1, (from, to, amount, exact) => RotationTolerance.GetAngle(Quaternion.Lerp(from, to, amount), exact));
		await Assert.That(worst).IsLessThanOrEqualTo(RotationTolerance.Default.Limit);
	}

	/// <summary>
	/// After each quarter of the time, the object has turned a whole number of times.
	/// </summary>
	[Test]
	public async Task AFullTurnIsNotLost()
	{
		EulerCurve curve = new([ScalarCurve.Constant(0), Line(0, 4 * 360), ScalarCurve.Constant(0)], RotationOrder.OrderZXY);

		KeyedTrack<Quaternion> track = TrackSampler.Sample(curve, 1, RotationTolerance.Default);

		float turn = Enumerable.Range(1, track.Count - 1).Sum(key => RotationTolerance.GetAngle(track.Values[key - 1], track.Values[key]));
		await Assert.That(turn).IsEqualTo(4 * 360).Within(0.1f);
	}

	[Test]
	public async Task AValueThatStaysHasOneKey()
	{
		KeyedTrack<Vector3> still = TrackSampler.Sample(new VectorCurve([Line(1, 1), Line(2, 2.00001f), Line(3, 3)]), 1, PositionTolerance);
		KeyedTrack<Quaternion> negated = TrackSampler.Sample(new RotationCurve([ScalarCurve.Constant(0), ScalarCurve.Constant(0), ScalarCurve.Constant(0), Step(1, -1)]), 1, RotationTolerance.Default);

		using (Assert.Multiple())
		{
			await Assert.That(still.Count).IsEqualTo(1);
			await Assert.That(still.Times[0]).IsEqualTo(0);
			await Assert.That(still.Values[0]).IsEqualTo(new Vector3(1, 2, 3));
			await Assert.That(negated.Count).IsEqualTo(1).Because("a quaternion and its negative are the same rotation");
		}
	}

	[Test]
	public async Task APoseHasOneKey()
	{
		KeyedTrack<Vector3> track = TrackSampler.Sample(new VectorCurve([Line(1, 5), Step(2, 5), Line(3, 5)]), 0, PositionTolerance);

		using (Assert.Multiple())
		{
			await Assert.That(track.Count).IsEqualTo(1);
			await Assert.That(track.Values[0]).IsEqualTo(new Vector3(1, 2, 3));
		}
	}

	[Test]
	public async Task ACurveWithOnlyStepsBecomesAStepTrack()
	{
		ScalarCurve steps = new([0, 0.3f, 0.6f, 0.9f], [CubicPiece.Constant(0), CubicPiece.Constant(1), CubicPiece.Constant(1), CubicPiece.Constant(3)]);

		KeyedTrack<Vector3> track = TrackSampler.Sample(new VectorCurve([steps, ScalarCurve.Constant(0), ScalarCurve.Constant(0)]), 1, PositionTolerance);

		using (Assert.Multiple())
		{
			await Assert.That(track.Interpolation).IsEqualTo(TrackInterpolation.Step);
			await Assert.That(string.Join(' ', track.Times)).IsEqualTo("0 0.3 0.9 1");
			await Assert.That(string.Join(' ', track.Values.Select(value => value.X))).IsEqualTo("0 1 3 3");
		}
	}

	/// <summary>
	/// The step of one component is a step of the whole value, and the other component moves on through it.
	/// </summary>
	[Test]
	public async Task AStepBesideAMovementKeepsADistanceThatBlenderKeeps()
	{
		VectorCurve curve = new([Step(0, 1), Line(0, 1), ScalarCurve.Constant(0)]);

		KeyedTrack<Vector3> track = TrackSampler.Sample(curve, 1, PositionTolerance);

		using (Assert.Multiple())
		{
			await Assert.That(track.Interpolation).IsEqualTo(TrackInterpolation.Linear);
			await Assert.That(string.Join(' ', track.Times)).IsEqualTo("0 0.499 0.5 1");
			await Assert.That(Vector3.Distance(track.Values[1], new Vector3(0, 0.499f, 0))).IsLessThan(1e-6f);
			await Assert.That(Vector3.Distance(track.Values[2], new Vector3(1, 0.5f, 0))).IsLessThan(1e-6f);
		}
	}

	/// <summary>
	/// Rounding leaves tiny jumps in the curves of real games. With a hold key for each, the file would have twice as many keys.
	/// </summary>
	[Test]
	public async Task ATinyJumpIsNotAStep()
	{
		ScalarCurve curve = new([0, 0.5f], [CubicPiece.Line(0, 0.5, 0.5), CubicPiece.Line(0.50005, 0, 0.5)]);

		KeyedTrack<Vector3> track = TrackSampler.Sample(new VectorCurve([curve, ScalarCurve.Constant(0), ScalarCurve.Constant(0)]), 1, PositionTolerance);

		await Assert.That(string.Join(' ', track.Times)).IsEqualTo("0 0.5 1");
	}

	/// <summary>
	/// Blender joins keys that are closer than 0.42 ms at 24 frames per second. The value would then slide through the whole time
	/// before them.
	/// </summary>
	[Test]
	public async Task KeysAreNotSoCloseThatBlenderJoinsThem()
	{
		ScalarCurve curve = new([0, 0.5f, 0.5002f], [CubicPiece.Constant(0), CubicPiece.Line(0, 1, 0.0002), CubicPiece.Constant(1)]);

		KeyedTrack<Vector3> track = TrackSampler.Sample(new VectorCurve([curve, ScalarCurve.Constant(0), ScalarCurve.Constant(0)]), 1, PositionTolerance);

		using (Assert.Multiple())
		{
			await Assert.That(Enumerable.Range(1, track.Count - 1).Min(key => track.Times[key] - track.Times[key - 1])).IsGreaterThan(0.00042f);
			await Assert.That(track.GetPoint(0.499f).X).IsEqualTo(0);
			await Assert.That(track.GetPoint(0.501f).X).IsEqualTo(1);
		}
	}

	/// <summary>
	/// The place of a jump is more important than that of a bend.
	/// </summary>
	[Test]
	public async Task AStepIsKeptWhenAnotherKeyIsClose()
	{
		ScalarCurve bend = new([0, 0.4998f], [CubicPiece.Constant(0), CubicPiece.Line(0, 1, 1)]);

		KeyedTrack<Vector3> track = TrackSampler.Sample(new VectorCurve([Step(0, 1), bend, ScalarCurve.Constant(0)]), 1, PositionTolerance);

		await Assert.That(string.Join(' ', track.Times)).IsEqualTo("0 0.499 0.5 1");
	}

	/// <summary>
	/// A game can have a clip of 20 minutes in which little happens.
	/// </summary>
	[Test]
	public async Task ALongQuietClipStaysSmall()
	{
		const float length = 1200;
		ScalarCurve curve = LegacyKey.CreateCurve([new LegacyKey(0, 0, 0, 0), new LegacyKey(600, 0, 0, 0), new LegacyKey(601, 1, 0, 0), new LegacyKey(length, 1, 0, 0)], true);

		KeyedTrack<Vector3> track = TrackSampler.Sample(new VectorCurve([curve, ScalarCurve.Constant(0), ScalarCurve.Constant(0)]), length, PositionTolerance);

		using (Assert.Multiple())
		{
			await Assert.That(track.Count).IsLessThan(100);
			await Assert.That(track.End).IsEqualTo(length);
			await Assert.That(track.GetPoint(600)).IsEqualTo(Vector3.Zero);
			await Assert.That(track.GetPoint(601).X).IsEqualTo(1);
		}
	}

	/// <summary>
	/// Many games store a key for each frame, although most of them lie on a line.
	/// </summary>
	[Test]
	public async Task KeysOnALineAreLeftOut()
	{
		const int frameCount = 300;
		float[] times = Enumerable.Range(0, frameCount + 1).Select(i => i / 60f).ToArray();
		ScalarCurve curve = new(times, times.Select((time, i) => CubicPiece.Line(Math.Abs(time - 2), Math.Abs((i + 1) / 60f - 2), 1 / 60d)));

		KeyedTrack<Vector3> track = TrackSampler.Sample(new VectorCurve([curve, curve, curve]), frameCount / 60f, PositionTolerance);

		await Assert.That(string.Join(' ', track.Times)).IsEqualTo("0 2 5");
	}

	[Test]
	public async Task ValuesThatAreNotFiniteAreRefused()
	{
		ScalarCurve broken = new([0, 0.5f], [CubicPiece.Constant(0), CubicPiece.Constant(double.NaN)]);
		ScalarCurve zero = ScalarCurve.Constant(0);

		await Assert.That(() => TrackSampler.Sample(new VectorCurve([broken, zero, zero]), 1, PositionTolerance)).Throws<InvalidDataException>();
	}

	/// <summary>
	/// Without a limit, this would take millions of keys.
	/// </summary>
	[Test]
	public async Task ADamagedCurveDoesNotFillTheMemory()
	{
		const float length = 40000;
		ScalarCurve angle = new([0], [CubicPiece.Line(0, 1e30, length)]);
		EulerCurve curve = new([angle, ScalarCurve.Constant(0), ScalarCurve.Constant(0)], RotationOrder.OrderZXY);

		await Assert.That(() => TrackSampler.Sample(curve, length, RotationTolerance.Default)).Throws<InvalidDataException>();
	}

	/// <summary>
	/// Goes over the track as a player of the file does. Parts of a millisecond are left out, because there the file cannot always
	/// show what the game shows: between the hold key and a step, and where closer keys would be needed.
	/// </summary>
	private static float GetLargestError<T>(ValueCurve<T> curve, KeyedTrack<T> track, float length, Func<T, T, float, T, float> getError) where T : struct
	{
		float worst = 0;
		if (track.Count == 1)
		{
			return Enumerable.Range(0, CheckCount).Max(i => getError(track.Values[0], track.Values[0], 0, curve.Evaluate(length * i / CheckCount)));
		}
		for (int key = 1; key < track.Count; key++)
		{
			float start = track.Times[key - 1];
			float end = track.Times[key];
			bool isShort = end - start < TrackSampler.ShortestSegment * 1.01f;
			for (int i = 0; i < CheckCount && !isShort; i++)
			{
				float time = start + (end - start) * i / CheckCount;
				float amount = track.Interpolation is TrackInterpolation.Step ? 0 : (time - start) / (end - start);
				worst = Math.Max(worst, getError(track.Values[key - 1], track.Values[key], amount, curve.Evaluate(time)));
			}
		}
		return worst;
	}

	private static ScalarCurve Line(float start, float end) => new([0, 1], [CubicPiece.Line(start, end, 1), CubicPiece.Constant(end)]);

	private static ScalarCurve Step(float before, float after) => new([0, 0.5f], [CubicPiece.Constant(before), CubicPiece.Constant(after)]);
}
