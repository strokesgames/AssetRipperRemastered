using AssetRipper.Export.Modules.Models.Characters.Clips;
using AssetRipper.SourceGenerated.Enums;

namespace AssetRipper.Export.Tests.Models.Characters.Clips;

/// <summary>
/// Curves between keys with slopes.
/// </summary>
internal class LegacyKeyTests
{
	[Test]
	public async Task ThePieceBetweenTwoKeysHasTheirSlopes()
	{
		ScalarCurve curve = LegacyKey.CreateCurve([new LegacyKey(1, 2, 99, 4), new LegacyKey(3, 5, -2, 99)], true);

		using (Assert.Multiple())
		{
			await Assert.That(curve.Evaluate(1)).IsEqualTo(2);
			// The Hermite formula in the middle: half the sum of the values and an eighth of the difference of the slopes, for 2 seconds.
			await Assert.That(curve.Evaluate(2)).IsEqualTo(3.5f + 2 * (4f - -2f) / 8).Within(1e-6f);
			await Assert.That(curve.EvaluateBefore(3)).IsEqualTo(5).Within(1e-6f);
			await Assert.That(curve.Evaluate(4)).IsEqualTo(5);
		}
	}

	[Test]
	[Arguments(float.PositiveInfinity, 0f)]
	[Arguments(0f, float.PositiveInfinity)]
	[Arguments(0f, float.NegativeInfinity)]
	public async Task AnInfiniteSlopeHoldsTheValue(float outSlope, float inSlope)
	{
		ScalarCurve curve = LegacyKey.CreateCurve([new LegacyKey(0, 2, 0, outSlope), new LegacyKey(1, 5, inSlope, 0)], true);

		using (Assert.Multiple())
		{
			await Assert.That(curve.Evaluate(0.5f)).IsEqualTo(2);
			await Assert.That(curve.EvaluateBefore(1)).IsEqualTo(2);
			await Assert.That(curve.Evaluate(1)).IsEqualTo(5);
		}
	}

	[Test]
	[Arguments(true, 5f)]
	[Arguments(false, 2f)]
	public async Task MinusInfinityJumpsAtTheFirstKeyInNewVersions(bool negativeInfinityIsJump, float expected)
	{
		ScalarCurve curve = LegacyKey.CreateCurve([new LegacyKey(0, 2, 0, float.NegativeInfinity), new LegacyKey(1, 5, 0, 0)], negativeInfinityIsJump);

		await Assert.That(curve.Evaluate(0.5f)).IsEqualTo(expected);
	}

	/// <summary>
	/// With weights, the curve is a Bezier curve in the plane of time and value.
	/// </summary>
	[Test]
	public async Task WeightedTangentsFollowTheBezierCurve()
	{
		LegacyKey from = new(1, 2, 0, 3, 0.3f, 0.9f, WeightedMode.Out);
		LegacyKey to = new(3, 5, -1, 0, 0.6f, 0.3f, WeightedMode.In);
		ScalarCurve curve = LegacyKey.CreateCurve([from, to], true);
		double worst = 0;
		for (int i = 0; i <= 100; i++)
		{
			double t = i / 100d;
			double time = Bezier(1, 1 + 2 * 0.9, 3 - 2 * 0.6, 3, t);
			double value = Bezier(2, 2 + 2 * 0.9 * 3, 5 - 2 * 0.6 * -1, 5, t);
			worst = Math.Max(worst, Math.Abs(curve.EvaluateBefore((float)time) - value));
		}

		using (Assert.Multiple())
		{
			await Assert.That(worst).IsLessThan(1e-5);
			await Assert.That(curve.Evaluate(1)).IsEqualTo(2);
			await Assert.That(curve.Evaluate(3)).IsEqualTo(5);
		}
	}

	[Test]
	[Arguments(WeightedMode.None, WeightedMode.None, false)]
	[Arguments(WeightedMode.In, WeightedMode.Out, false)]
	[Arguments(WeightedMode.Out, WeightedMode.None, true)]
	[Arguments(WeightedMode.None, WeightedMode.In, true)]
	[Arguments(WeightedMode.Both, WeightedMode.Both, true)]
	public async Task OnlyWeightsThatAreOnCount(WeightedMode first, WeightedMode second, bool isDifferent)
	{
		ScalarCurve plain = LegacyKey.CreateCurve([new LegacyKey(0, 0, 0, 2), new LegacyKey(1, 1, 1, 0)], true);

		ScalarCurve curve = LegacyKey.CreateCurve([new LegacyKey(0, 0, 0, 2, 0.8f, 0.8f, first), new LegacyKey(1, 1, 1, 0, 0.1f, 0.1f, second)], true);

		float difference = Enumerable.Range(0, 101).Max(i => Math.Abs(curve.Evaluate(i / 100f) - plain.Evaluate(i / 100f)));
		await Assert.That(difference > 0.01f).IsEqualTo(isDifferent);
	}

	[Test]
	public async Task AWeightOfAThirdChangesNothing()
	{
		LegacyKey first = new(0, 0, 0, 5);
		LegacyKey second = new(2, 1, -3, 0);
		ScalarCurve plain = LegacyKey.CreateCurve([first, second], true);
		ScalarCurve weighted = LegacyKey.CreateCurve([first with { WeightedMode = WeightedMode.Both }, second with { WeightedMode = WeightedMode.Both }], true);

		float worst = Enumerable.Range(0, 101).Max(i => Math.Abs(plain.Evaluate(i / 50f) - weighted.Evaluate(i / 50f)));

		await Assert.That(worst).IsLessThan(1e-5f);
	}

	[Test]
	public async Task TheLastOfTwoKeysAtOneTimeCounts()
	{
		ScalarCurve curve = LegacyKey.CreateCurve([new LegacyKey(0, 0, 0, 1), new LegacyKey(1, 1, 1, 0), new LegacyKey(1, 7, 0, 0), new LegacyKey(2, 7, 0, 0)], true);

		using (Assert.Multiple())
		{
			await Assert.That(curve.EvaluateBefore(1)).IsEqualTo(1);
			await Assert.That(curve.Evaluate(1)).IsEqualTo(7);
			await Assert.That(curve.Evaluate(1.5f)).IsEqualTo(7);
		}
	}

	private static double Bezier(double a, double b, double c, double d, double t)
	{
		double s = 1 - t;
		return s * s * s * a + 3 * s * s * t * b + 3 * s * t * t * c + t * t * t * d;
	}
}
