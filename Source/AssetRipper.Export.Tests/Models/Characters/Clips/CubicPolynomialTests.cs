using AssetRipper.Export.Modules.Models.Characters.Clips;

namespace AssetRipper.Export.Tests.Models.Characters.Clips;

/// <summary>
/// The function behind most segments of a curve.
/// </summary>
internal class CubicPolynomialTests
{
	private const int CaseCount = 500;
	private const int StepCount = 400;

	[Test]
	public async Task SlopesAndValuesAtTheKeysAreMet()
	{
		CubicPolynomial polynomial = CubicPolynomial.FromSlopes(2, 3, 5, -4, 0.5);

		using (Assert.Multiple())
		{
			await Assert.That(polynomial.Evaluate(0)).IsEqualTo(2);
			await Assert.That(polynomial.Evaluate(0.5)).IsEqualTo(5).Within(1e-12);
			await Assert.That(GetSlope(polynomial, 0)).IsEqualTo(3).Within(1e-5);
			await Assert.That(GetSlope(polynomial, 0.5)).IsEqualTo(-4).Within(1e-5);
		}
	}

	/// <summary>
	/// Compares with many values between the two places. Half of the cases have a zero in front, as lines and parabolas do.
	/// </summary>
	[Test]
	public async Task TheRangeIsExact()
	{
		Random random = new(1);
		double worstMissed = 0;
		double worstUnused = 0;
		for (int i = 0; i < CaseCount; i++)
		{
			CubicPolynomial polynomial = CreateRandom(random, i);
			double from = random.NextDouble() * 2 - 1;
			double to = from + random.NextDouble() * 2;
			double[] values = Enumerable.Range(0, StepCount + 1).Select(step => polynomial.Evaluate(from + (to - from) * step / StepCount)).ToArray();

			(double min, double max) = polynomial.GetRange(from, to);

			worstMissed = Math.Max(worstMissed, Math.Max(min - values.Min(), values.Max() - max));
			worstUnused = Math.Max(worstUnused, Math.Max(values.Min() - min, max - values.Max()));
		}

		using (Assert.Multiple())
		{
			await Assert.That(worstMissed).IsLessThan(1e-12);
			await Assert.That(worstUnused).IsLessThan(1e-2);
		}
	}

	[Test]
	public async Task EveryCrossingIsFound()
	{
		Random random = new(2);
		int crossingCount = 0;
		for (int i = 0; i < CaseCount; i++)
		{
			CubicPolynomial polynomial = CreateRandom(random, i);
			double value = random.NextDouble() * 4 - 2;
			List<double> crossings = polynomial.FindCrossings(value, -1, 1).ToList();
			double[] places = [-1, .. crossings, 1];

			// Between two crossings, the function stays on one side of the value.
			for (int part = 1; part < places.Length; part++)
			{
				double[] differences = Enumerable.Range(1, StepCount - 1)
					.Select(step => polynomial.Evaluate(places[part - 1] + (places[part] - places[part - 1]) * step / StepCount) - value)
					.ToArray();
				if (differences.Min() < -1e-6 && differences.Max() > 1e-6)
				{
					Assert.Fail($"{polynomial} crosses {value} between {places[part - 1]} and {places[part]}.");
				}
			}
			if (crossings.Any(crossing => Math.Abs(polynomial.Evaluate(crossing) - value) > 1e-9))
			{
				Assert.Fail($"{polynomial} does not have the value {value} at {string.Join(", ", crossings)}.");
			}
			crossingCount += crossings.Count;
		}

		await Assert.That(crossingCount).IsGreaterThan(CaseCount / 4);
	}

	private static CubicPolynomial CreateRandom(Random random, int index)
	{
		return new CubicPolynomial(
			index % 4 == 0 ? 0 : random.NextDouble() * 8 - 4,
			index % 8 == 0 ? 0 : random.NextDouble() * 8 - 4,
			random.NextDouble() * 8 - 4,
			random.NextDouble() * 4 - 2);
	}

	private static double GetSlope(CubicPolynomial polynomial, double x) => (polynomial.Evaluate(x + 1e-6) - polynomial.Evaluate(x - 1e-6)) / 2e-6;
}
