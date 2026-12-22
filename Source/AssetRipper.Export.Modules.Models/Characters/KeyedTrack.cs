using SharpGLTF.Animations;
using System.Diagnostics;

namespace AssetRipper.Export.Modules.Models.Characters;

/// <summary>
/// The finished keys of one animated property, exactly as they go into the file.
/// </summary>
/// <remarks>
/// SharpGLTF's own curve builder moves the key at 2 when the tangent of the key at 1 is set, and it loses the steps of a track
/// that has steps and straight lines. This class hands keys over without any change. <see cref="KeyedTrackBuilder{T}"/> makes
/// one from keys and steps.
/// <para>
/// Everything before the first key has the value of the first key, and everything after the last key that of the last one.
/// </para>
/// </remarks>
/// <typeparam name="T">One of the types that <see cref="TrackValues"/> knows.</typeparam>
[DebuggerDisplay("{Count} keys, {Interpolation}")]
internal sealed class KeyedTrack<T> : ICurveSampler<T>, IConvertibleCurve<T> where T : struct
{
	private readonly float[] times;
	private readonly T[] values;

	/// <param name="times">The times of the keys in seconds, from 0 upwards and each one later than the one before.</param>
	/// <param name="values">One value for each time.</param>
	/// <param name="interpolation">How the value gets from one key to the next.</param>
	/// <exception cref="ArgumentException">The keys are not valid, for example because a value is not finite.</exception>
	public KeyedTrack(IEnumerable<float> times, IEnumerable<T> values, TrackInterpolation interpolation = TrackInterpolation.Linear)
	{
		this.times = times.ToArray();
		this.values = values.ToArray();
		Interpolation = interpolation;

		if (this.times.Length == 0 || this.times.Length != this.values.Length)
		{
			throw new ArgumentException($"A track needs at least one key and one value for each key, not {this.times.Length} times and {this.values.Length} values.", nameof(times));
		}
		for (int i = 0; i < this.times.Length; i++)
		{
			float time = this.times[i];
			if (!float.IsFinite(time) || time < 0 || (i > 0 && time <= this.times[i - 1]))
			{
				throw new ArgumentException($"The time {time} of key {i} is not valid.", nameof(times));
			}
			if (!TrackValues.IsFinite(this.values[i]))
			{
				throw new ArgumentException($"The value at {time} s is not finite.", nameof(values));
			}
		}
	}

	/// <summary>
	/// A track that keeps one value all the time.
	/// </summary>
	public static KeyedTrack<T> Constant(T value) => new([0], [value]);

	/// <summary>
	/// The number of keys, which is never 0.
	/// </summary>
	public int Count => times.Length;

	/// <summary>
	/// The times of the keys in seconds.
	/// </summary>
	public IReadOnlyList<float> Times => times;

	/// <summary>
	/// The value of each key.
	/// </summary>
	public IReadOnlyList<T> Values => values;

	public TrackInterpolation Interpolation { get; }

	/// <summary>
	/// The time of the last key.
	/// </summary>
	public float End => times[^1];

	/// <summary>
	/// The same keys with converted values, for example in the coordinate system of glTF.
	/// </summary>
	public KeyedTrack<TResult> Convert<TResult>(Func<T, TResult> conversion) where TResult : struct
	{
		return new KeyedTrack<TResult>(times, values.Select(conversion), Interpolation);
	}

	/// <summary>
	/// The same track, but not shorter than a time. A clip in the file is as long as its longest track.
	/// </summary>
	public KeyedTrack<T> ExtendTo(float time)
	{
		return time <= End ? this : new KeyedTrack<T>(times.Append(time), values.Append(values[^1]), Interpolation);
	}

	/// <summary>
	/// The value at a time, as a player of the file calculates it.
	/// </summary>
	public T GetPoint(float offset)
	{
		int index = Array.BinarySearch(times, offset);
		if (index >= 0)
		{
			return values[index];
		}
		int next = ~index;
		if (next == 0 || next == times.Length || Interpolation is TrackInterpolation.Step)
		{
			return values[Math.Max(next - 1, 0)];
		}
		return TrackValues.Interpolate(values[next - 1], values[next], (offset - times[next - 1]) / (times[next] - times[next - 1]));
	}

	int IConvertibleCurve<T>.MaxDegree => Interpolation is TrackInterpolation.Step ? 0 : 1;

	IReadOnlyDictionary<float, T> IConvertibleCurve<T>.ToStepCurve() => ToDictionary();

	IReadOnlyDictionary<float, T> IConvertibleCurve<T>.ToLinearCurve() => ToDictionary();

	IReadOnlyDictionary<float, (T TangentIn, T Value, T TangentOut)> IConvertibleCurve<T>.ToSplineCurve() => throw new NotSupportedException();

	/// <summary>
	/// The keys never change, so there is no need for a copy.
	/// </summary>
	IConvertibleCurve<T> IConvertibleCurve<T>.Clone() => this;

	private Dictionary<float, T> ToDictionary()
	{
		Dictionary<float, T> result = new(times.Length);
		for (int i = 0; i < times.Length; i++)
		{
			result.Add(times[i], values[i]);
		}
		return result;
	}
}
