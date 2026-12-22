namespace AssetRipper.Export.Modules.Models.Characters;

/// <summary>
/// Makes a <see cref="KeyedTrack{T}"/> from keys and steps that are added in the order of their times.
/// </summary>
/// <remarks>
/// A file has one kind of interpolation for a whole track. A track that only has steps becomes a
/// <see cref="TrackInterpolation.Step"/> track. In any other track, a step needs a second key shortly before it that holds the
/// old value. Blender joins keys that are 0.01 frames or less apart, and a joined step slides through the whole time before it.
/// So the distance is <see cref="StepWidth"/>, which is 0.024 frames at 24 frames per second.
/// </remarks>
internal sealed class KeyedTrackBuilder<T> where T : struct
{
	/// <summary>
	/// The time in seconds that a step takes in a track with straight lines.
	/// </summary>
	public const float StepWidth = 0.001f;

	private readonly List<Key> keys = [];

	/// <summary>
	/// The number of keys and steps that were added.
	/// </summary>
	public int Count => keys.Count;

	/// <summary>
	/// Adds a value that is reached in a straight line from the key before.
	/// </summary>
	public void AddKey(float time, T value)
	{
		AddStep(time, value, value);
	}

	/// <summary>
	/// Adds a jump.
	/// </summary>
	/// <param name="time">The time from which on the new value counts.</param>
	/// <param name="before">The value that is reached right before the jump. The first key has nothing before it and ignores this.</param>
	/// <param name="after">The value from the jump on.</param>
	public void AddStep(float time, T before, T after)
	{
		if (keys.Count == 0)
		{
			before = after;
		}
		else
		{
			Key last = keys[^1];
			if (time <= last.Time)
			{
				throw new ArgumentException($"The key at {time} s comes after the key at {last.Time} s.", nameof(time));
			}
			// Neighbors on different halves of the sphere would turn the long way around in a player that does not check this.
			before = TrackValues.AlignTo(before, last.After);
			after = TrackValues.AlignTo(after, before);
		}
		keys.Add(new Key(time, before, after));
	}

	/// <summary>
	/// Makes the track from everything that was added.
	/// </summary>
	/// <exception cref="ArgumentException">Nothing was added, or a time or value is not valid.</exception>
	public KeyedTrack<T> Build()
	{
		return HasOnlySteps() ? BuildSteps() : BuildLines();
	}

	private bool HasOnlySteps()
	{
		bool hasStep = false;
		for (int i = 1; i < keys.Count; i++)
		{
			if (!TrackValues.AreEqual(keys[i - 1].After, keys[i].Before))
			{
				return false;
			}
			hasStep |= keys[i].IsStep;
		}
		return hasStep;
	}

	private KeyedTrack<T> BuildSteps()
	{
		// The last key stays even without a step, because it can be what gives the clip its length.
		Key[] steps = keys.Where((key, i) => i == 0 || i == keys.Count - 1 || key.IsStep).ToArray();
		return new KeyedTrack<T>(steps.Select(key => key.Time), steps.Select(key => key.After), TrackInterpolation.Step);
	}

	private KeyedTrack<T> BuildLines()
	{
		List<float> times = new(keys.Count);
		List<T> values = new(keys.Count);
		for (int i = 0; i < keys.Count; i++)
		{
			Key key = keys[i];
			if (key.IsStep)
			{
				Key last = keys[i - 1];
				// Far from 0, neighboring numbers are further apart than the width.
				float holdTime = Math.Min(key.Time - StepWidth, MathF.BitDecrement(key.Time));
				// Without room for a second key, the whole time since the last key is shorter than a step.
				if (holdTime > last.Time)
				{
					times.Add(holdTime);
					values.Add(TrackValues.Interpolate(last.After, key.Before, (holdTime - last.Time) / (key.Time - last.Time)));
				}
			}
			times.Add(key.Time);
			values.Add(key.After);
		}
		return new KeyedTrack<T>(times, values);
	}

	private readonly record struct Key(float Time, T Before, T After)
	{
		public bool IsStep => !TrackValues.AreEqual(Before, After);
	}
}
