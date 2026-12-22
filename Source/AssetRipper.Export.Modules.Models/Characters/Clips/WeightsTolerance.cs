namespace AssetRipper.Export.Modules.Models.Characters.Clips;

/// <summary>
/// The tolerance for the weights of blend shapes, where 1 is the full shape.
/// </summary>
internal sealed class WeightsTolerance(float limit) : SampleTolerance<ArraySegment<float>>(limit)
{
	/// <summary>
	/// The tolerance for all weights.
	/// </summary>
	public static WeightsTolerance Default { get; } = new(0.001f);

	/// <summary>
	/// The largest difference between two weights of the same target.
	/// </summary>
	public override float GetDistance(ArraySegment<float> left, ArraySegment<float> right)
	{
		float distance = 0;
		for (int i = 0; i < left.Count; i++)
		{
			distance = Math.Max(distance, Math.Abs(left[i] - right[i]));
		}
		return distance;
	}
}
