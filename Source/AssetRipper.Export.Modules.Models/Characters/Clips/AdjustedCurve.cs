namespace AssetRipper.Export.Modules.Models.Characters.Clips;

/// <summary>
/// A curve whose values are changed in a way that can depend on the time.
/// </summary>
/// <param name="curve">The curve before the change.</param>
/// <param name="adjust">
/// Gives the new value for a time and an old value. During the whole clip, it adds less than one turn. That much cannot hide between
/// samples, so only the turn of the curve itself is counted.
/// </param>
internal sealed class AdjustedCurve<T>(ValueCurve<T> curve, Func<float, T, T> adjust) : ValueCurve<T> where T : struct
{
	public override T Evaluate(float time) => adjust(time, curve.Evaluate(time));

	public override T EvaluateBefore(float time) => adjust(time, curve.EvaluateBefore(time));

	public override float GetTurn(float from, float to) => curve.GetTurn(from, to);

	public override void AddKeyTimes(float end, ISet<float> times) => curve.AddKeyTimes(end, times);
}
