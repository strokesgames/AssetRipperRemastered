using AssetRipper.Import.Logging;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Subclasses.CompressedAnimationCurve;
using System.Numerics;

namespace AssetRipper.Export.Modules.Models.Characters.Clips;

/// <summary>
/// Reads the rotation curves of legacy clips with the import setting "Keyframe Reduction and Compression".
/// </summary>
/// <remarks>
/// AssetStudio reads the times in the same way: each number is the time since the key before, in hundredths of a second.
/// </remarks>
internal static class CompressedRotations
{
	private const int ComponentCount = 4;
	private const float TimeUnit = 0.01f;

	/// <summary>
	/// Unpacks the four components of each key.
	/// </summary>
	/// <param name="curve">The packed curve.</param>
	/// <param name="clipName">The name of the clip for the log.</param>
	/// <exception cref="InvalidDataException">There are not as many times as rotations.</exception>
	public static LegacyKey[][] Read(ICompressedAnimationCurve curve, string clipName)
	{
		int[] steps = curve.Times.UnpackInts();
		Quaternion[] values = curve.Values.Unpack();
		if (steps.Length != values.Length)
		{
			throw new InvalidDataException($"A compressed curve has {steps.Length} times and {values.Length} rotations.");
		}

		float[] times = new float[steps.Length];
		long time = 0;
		for (int i = 0; i < steps.Length; i++)
		{
			time += steps[i];
			times[i] = time * TimeUnit;
		}

		float[][] slopes = ReadSlopes(curve, times, values, clipName);
		LegacyKey[][] keys = new LegacyKey[values.Length][];
		for (int i = 0; i < keys.Length; i++)
		{
			keys[i] = Enumerable.Range(0, ComponentCount)
				.Select(component => new LegacyKey(times[i], values[i][component], slopes[i][component], slopes[i + 1][component]))
				.ToArray();
		}
		return keys;
	}

	/// <summary>
	/// Reads the slopes of the parts between the keys, with one part before the first key and one after the last.
	/// </summary>
	/// <remarks>
	/// Both ends of a part have the same slope. No source says more about the numbers, so when there are not as many as expected,
	/// the value goes to the next key in a straight line.
	/// </remarks>
	private static float[][] ReadSlopes(ICompressedAnimationCurve curve, float[] times, Quaternion[] values, string clipName)
	{
		float[] slopes = curve.Slopes.NumItems == 0 ? [] : curve.Slopes.Unpack();
		if (slopes.Length == ComponentCount * (values.Length + 1))
		{
			return slopes.Chunk(ComponentCount).ToArray();
		}

		Logger.Warning(LogCategory.Export, $"The clip '{clipName}' has compressed rotations with {values.Length} keys and {slopes.Length} slopes. The slopes are not used.");
		float[][] result = new float[values.Length + 1][];
		for (int i = 0; i < result.Length; i++)
		{
			bool isBetweenKeys = i > 0 && i < values.Length && times[i] > times[i - 1];
			result[i] = Enumerable.Range(0, ComponentCount)
				.Select(component => isBetweenKeys ? (values[i][component] - values[i - 1][component]) / (times[i] - times[i - 1]) : 0)
				.ToArray();
		}
		return result;
	}
}
