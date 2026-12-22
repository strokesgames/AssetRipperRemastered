namespace AssetRipper.Export.Modules.Models.Characters.Clips;

/// <summary>
/// Finds few keys that show an exact curve within a tolerance.
/// </summary>
/// <remarks>
/// A file could keep Unity's keys and their slopes, but Blender throws slopes away and invents its own. So the keys are joined by
/// straight lines. This starts at the keys of the curve, halves every part that is not straight enough, and in the end leaves out
/// the keys that the others do not need.
/// </remarks>
internal static class TrackSampler
{
	/// <summary>
	/// Parts of this length in seconds are not halved any more. Blender would join keys that are much closer.
	/// </summary>
	public const float ShortestSegment = 0.001f;

	/// <param name="curve">The curve, which starts at 0.</param>
	/// <param name="length">The time at which the track ends. With 0, it has one key.</param>
	/// <param name="tolerance">How exact the keys have to be.</param>
	/// <exception cref="InvalidDataException">The curve has values that are not finite, or it needs too many keys.</exception>
	public static KeyedTrack<T> Sample<T>(ValueCurve<T> curve, float length, SampleTolerance<T> tolerance) where T : struct
	{
		return new Sampler<T>(curve, length, tolerance).Sample();
	}

	private sealed class Sampler<T>(ValueCurve<T> curve, float length, SampleTolerance<T> tolerance) where T : struct
	{
		/// <summary>
		/// Each part is divided into this many pieces, and compared with the curve where they meet.
		/// </summary>
		private const int CheckCount = 8;

		/// <summary>
		/// Between the places that are compared, the error of a cubic curve can be up to 1.082 times as large as at them.
		/// </summary>
		private const float CheckedShare = 0.92f;

		/// <summary>
		/// A jump up to this share of the tolerance is not a step. Rounded numbers often leave a tiny one.
		/// </summary>
		private const float StepShare = 0.5f;

		/// <summary>
		/// No keys are closer than this in seconds, because Blender would join them.
		/// </summary>
		private const float ShortestKeyDistance = KeyedTrackBuilder<T>.StepWidth / 2;

		/// <summary>
		/// No real clip comes near this number. Without a limit, a damaged length or slope could fill the memory.
		/// </summary>
		private const int MaxSampleCount = 1 << 22;

		private readonly KeyedTrackBuilder<T> builder = new();

		/// <summary>
		/// The exact values since the last step, in the order of their times.
		/// </summary>
		private readonly List<Point> samples = [];

		/// <summary>
		/// The indices of those samples that can become keys, which are all but the ones that are only compared.
		/// </summary>
		private readonly List<int> candidates = [];

		private int sampleCount;

		public KeyedTrack<T> Sample()
		{
			List<Jump> keys = GetCurveKeys();
			T first = keys[0].After;
			builder.AddKey(0, first);
			Restart(0, first);
			bool isConstant = true;
			for (int i = 1; i < keys.Count; i++)
			{
				Jump key = keys[i];
				bool isStep = IsStep(key);
				Point last = samples[^1];
				AddSegment(last.Time, last.Value, key.Time, isStep ? key.Before : key.After);
				if (isStep || i == keys.Count - 1)
				{
					isConstant &= !isStep && samples.All(sample => IsClose(tolerance.GetDistance(first, sample.Value)));
					AddKeys(key.After);
					Restart(key.Time, key.After);
				}
			}
			return isConstant ? KeyedTrack<T>.Constant(first) : builder.Build();
		}

		/// <summary>
		/// Gets the places at which the curve can jump or bend, with 0 as the first and the length as the last one.
		/// </summary>
		/// <remarks>
		/// Of places that are too close to each other, only one is kept. The curve between them is not lost, because the parts next
		/// to it are halved until they fit.
		/// </remarks>
		private List<Jump> GetCurveKeys()
		{
			List<Jump> result = [CreateJump(0)];
			SortedSet<float> times = [];
			if (length > ShortestKeyDistance)
			{
				curve.AddKeyTimes(length, times);
				times.Add(length);
			}
			foreach (float time in times)
			{
				Jump key = CreateJump(time);
				if (time - result[^1].Time >= ShortestKeyDistance)
				{
					result.Add(key);
				}
				else if (result.Count > 1 && (time == length || (IsStep(key) && !IsStep(result[^1]))))
				{
					result[^1] = key;
				}
			}
			return result;
		}

		private Jump CreateJump(float time) => new(time, Check(curve.EvaluateBefore(time), time), Check(curve.Evaluate(time), time));

		private bool IsStep(Jump key) => tolerance.GetDistance(key.Before, key.After) > tolerance.Limit * StepShare;

		/// <summary>
		/// Adds samples from the last one to a later time, so close to each other that straight lines between them are enough.
		/// </summary>
		private void AddSegment(float from, T fromValue, float to, T toValue)
		{
			float middle = from + (to - from) / 2;
			bool canBeHalved = to - from > ShortestSegment && middle > from && middle < to;
			int count = samples.Count;
			if (!TryAddChecks(from, fromValue, to, toValue) && canBeHalved)
			{
				samples.RemoveRange(count, samples.Count - count);
				T middleValue = Evaluate(middle);
				AddSegment(from, fromValue, middle, middleValue);
				AddSegment(middle, middleValue, to, toValue);
				return;
			}
			samples.Add(new Point(to, toValue));
			candidates.Add(samples.Count - 1);
		}

		/// <summary>
		/// Adds the samples between two others that are only compared.
		/// </summary>
		/// <returns>Whether a straight line is good enough.</returns>
		private bool TryAddChecks(float from, T fromValue, float to, T toValue)
		{
			bool isGood = curve.GetTurn(from, to) <= tolerance.MaxKeyDistance;
			for (int i = 1; i < CheckCount; i++)
			{
				float time = from + (to - from) * i / CheckCount;
				T value = Evaluate(time);
				samples.Add(new Point(time, value));
				isGood &= IsClose(tolerance.GetError(fromValue, toValue, (time - from) / (to - from), value));
			}
			return isGood;
		}

		/// <summary>
		/// Adds the keys for all samples since the last step to the track.
		/// </summary>
		/// <param name="after">The value after the last sample, which is different when there is a step.</param>
		private void AddKeys(T after)
		{
			int last = candidates.Count - 1;
			int key = 0;
			while (key < last)
			{
				key = FindNextKey(key, last);
				Point sample = samples[candidates[key]];
				builder.AddStep(sample.Time, sample.Value, key == last ? after : sample.Value);
			}
		}

		/// <summary>
		/// Finds a candidate that is far away but can still be reached in a straight line.
		/// </summary>
		private int FindNextKey(int key, int last)
		{
			// The distance is doubled until it is too far, and then halved again, because trying every candidate takes a time
			// that grows with the square of their number.
			int good = key + 1;
			int bad = last + 1;
			for (int distance = 2; good < last; distance *= 2)
			{
				int next = Math.Min(key + distance, last);
				if (!IsStraight(key, next))
				{
					bad = next;
					break;
				}
				good = next;
			}
			while (bad - good > 1)
			{
				int middle = good + (bad - good) / 2;
				if (IsStraight(key, middle))
				{
					good = middle;
				}
				else
				{
					bad = middle;
				}
			}
			return good;
		}

		/// <summary>
		/// Whether a straight line between two candidates is good enough for all samples between them.
		/// </summary>
		private bool IsStraight(int from, int to)
		{
			Point start = samples[candidates[from]];
			Point end = samples[candidates[to]];
			if (tolerance.GetDistance(start.Value, end.Value) > tolerance.MaxKeyDistance)
			{
				return false;
			}
			for (int i = candidates[from] + 1; i < candidates[to]; i++)
			{
				Point sample = samples[i];
				if (!IsClose(tolerance.GetError(start.Value, end.Value, (sample.Time - start.Time) / (end.Time - start.Time), sample.Value)))
				{
					return false;
				}
			}
			return true;
		}

		private void Restart(float time, T value)
		{
			samples.Clear();
			candidates.Clear();
			samples.Add(new Point(time, value));
			candidates.Add(0);
		}

		private bool IsClose(float error) => error <= tolerance.Limit * CheckedShare;

		private T Evaluate(float time)
		{
			if (++sampleCount > MaxSampleCount)
			{
				throw new InvalidDataException($"The curve needs more than {MaxSampleCount} samples.");
			}
			return Check(curve.Evaluate(time), time);
		}

		private static T Check(T value, float time)
		{
			return TrackValues.IsFinite(value) ? value : throw new InvalidDataException($"The value at {time} s is not finite.");
		}

		/// <summary>
		/// The exact value at a time.
		/// </summary>
		private readonly record struct Point(float Time, T Value);

		/// <summary>
		/// The exact values right before and right after a key of the curve.
		/// </summary>
		private readonly record struct Jump(float Time, T Before, T After);
	}
}
