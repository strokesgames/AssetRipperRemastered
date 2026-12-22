namespace AssetRipper.Export.Modules.Models.Characters.Clips;

/// <summary>
/// How exact the keys of a track have to be.
/// </summary>
/// <param name="limit">The largest distance between what a player of the file shows and what the game shows.</param>
/// <typeparam name="T">One of the types that <see cref="TrackValues"/> knows.</typeparam>
internal abstract class SampleTolerance<T>(float limit) where T : struct
{
	/// <summary>
	/// The largest distance between what a player of the file shows and what the game shows.
	/// </summary>
	public float Limit { get; } = limit;

	/// <summary>
	/// The largest distance from one key to the next one, apart from steps.
	/// </summary>
	public virtual float MaxKeyDistance => float.PositiveInfinity;

	/// <summary>
	/// The distance between two values.
	/// </summary>
	public abstract float GetDistance(T left, T right);

	/// <summary>
	/// How far a player of the file is away from the exact value at a place between two keys.
	/// </summary>
	/// <param name="from">The first key.</param>
	/// <param name="to">The second key.</param>
	/// <param name="amount">The place between the keys, from 0 to 1.</param>
	/// <param name="exact">The value that the game has there.</param>
	public virtual float GetError(T from, T to, float amount, T exact) => GetDistance(TrackValues.Interpolate(from, to, amount), exact);
}
