using System.Numerics;

namespace AssetRipper.Export.Modules.Models.Characters.Clips;

/// <summary>
/// Keeps the animations of one file at a size that programs can still open.
/// </summary>
/// <remarks>
/// Every track costs about 460 bytes of text besides its keys, and the time to write it grows with the number of the other
/// tracks. A file with 410,000 tracks took more than a minute to write and had 207 MB of text.
/// </remarks>
/// <param name="maxTrackCount">The largest number of tracks.</param>
/// <param name="maxByteCount">The largest size of all keys together.</param>
internal sealed class TrackBudget(int maxTrackCount = TrackBudget.DefaultTrackCount, long maxByteCount = TrackBudget.DefaultByteCount)
{
	public const int DefaultTrackCount = 100_000;
	public const long DefaultByteCount = 256 << 20;

	private int trackCount;
	private long byteCount;

	/// <summary>
	/// Reserves the space for all clips of one object, or for none of them.
	/// </summary>
	public bool TryAdd(IReadOnlyList<SampledClip> clips)
	{
		int newTrackCount = trackCount;
		long newByteCount = byteCount;
		foreach (SampledClip clip in clips)
		{
			foreach (SampledTransform transform in clip.Transforms)
			{
				Count(transform.Position, 3);
				Count(transform.Rotation, 4);
				Count(transform.Scale, 3);
			}
			foreach (SampledBlendShapes shapes in clip.BlendShapes)
			{
				Count(shapes.Weights, shapes.Weights.Values[0].Count);
			}
		}
		if (newTrackCount > maxTrackCount || newByteCount > maxByteCount)
		{
			return false;
		}
		trackCount = newTrackCount;
		byteCount = newByteCount;
		return true;

		void Count<T>(KeyedTrack<T>? track, int numberCount) where T : struct
		{
			if (track is not null)
			{
				newTrackCount++;
				newByteCount += (long)track.Count * (numberCount + 1) * sizeof(float);
			}
		}
	}
}
