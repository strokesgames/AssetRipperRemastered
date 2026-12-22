namespace AssetRipper.Export.Modules.Models.Characters.Clips;

/// <summary>
/// A complete value of a clip, for example a position or a rotation, as an exact function of the time.
/// </summary>
/// <remarks>
/// Like a <see cref="ScalarCurve"/>, it starts at 0 and can jump at a key.
/// </remarks>
/// <typeparam name="T">One of the types that <see cref="TrackValues"/> knows.</typeparam>
internal abstract class ValueCurve<T> where T : struct
{
	/// <summary>
	/// The value from a time on.
	/// </summary>
	public abstract T Evaluate(float time);

	/// <summary>
	/// The value that is reached right before a time.
	/// </summary>
	public abstract T EvaluateBefore(float time);

	/// <summary>
	/// An upper limit in degrees for the angle between any two values from one time until right before another one. It is 0 for
	/// everything that cannot turn.
	/// </summary>
	/// <remarks>
	/// Samples alone do not show a full turn that lies between them.
	/// </remarks>
	public virtual float GetTurn(float from, float to) => 0;

	/// <summary>
	/// Adds the times between 0 and another time at which the curve can jump or bend.
	/// </summary>
	public abstract void AddKeyTimes(float end, ISet<float> times);
}
