using AssetRipper.Export.Modules.Models.Characters.Clips;

namespace AssetRipper.Export.Tests.Models.Characters.Clips;

/// <summary>
/// Makes curves of every kind with random keys. The same seed always gives the same curves.
/// </summary>
internal sealed class RandomCurves(int seed)
{
	private readonly Random random = new(seed);

	public float Next(float min, float max) => min + (max - min) * random.NextSingle();

	public int Next(int min, int max) => random.Next(min, max);

	/// <summary>
	/// Makes curves with keys at the same times, which are at least a tenth of a second apart.
	/// </summary>
	/// <param name="count">The number of curves.</param>
	/// <param name="length">The length of the clip. A key can also come later.</param>
	/// <param name="size">The largest value. Slopes go up to 5 times as much in a second.</param>
	/// <param name="hasSteps">Whether the value can jump at a key.</param>
	public ScalarCurve[] Create(int count, float length, float size, bool hasSteps)
	{
		List<float> times = [0];
		int keyCount = Next(2, 8);
		for (int i = 1; i < keyCount; i++)
		{
			times.Add(times[^1] + 0.1f + Next(0, length / keyCount));
		}
		return Enumerable.Range(0, count).Select(_ => CreateOne(times, size, hasSteps)).ToArray();
	}

	private ScalarCurve CreateOne(List<float> times, float size, bool hasSteps)
	{
		LegacyKey[] keys = times.Select(time =>
		{
			float slope = Next(-5 * size, 5 * size);
			bool isStep = hasSteps && Next(0, 3) == 0;
			return new LegacyKey(time, Next(-size, size), slope, isStep ? float.PositiveInfinity : slope);
		}).ToArray();
		return LegacyKey.CreateCurve(keys, true);
	}
}
