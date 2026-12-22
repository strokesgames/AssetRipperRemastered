namespace AssetRipper.Export.Modules.Models.Characters.Clips;

/// <summary>
/// A piece between two keys with weighted tangents.
/// </summary>
/// <remarks>
/// The piece is a Bezier curve in the plane of time and value, and the weights say how far the handles are from the keys. With
/// weights other than a third, the time does not pass evenly along the curve, so the place on the curve has to be found first.
/// </remarks>
internal sealed class WeightedPiece : CurvePiece
{
	private readonly CubicPolynomial times;
	private readonly CubicPolynomial values;

	/// <param name="start">The value of the first key.</param>
	/// <param name="startSlope">The slope at the first key.</param>
	/// <param name="startWeight">The length of the first handle, as a share of the time between the keys from 0 to 1.</param>
	/// <param name="end">The value of the second key.</param>
	/// <param name="endSlope">The slope at the second key.</param>
	/// <param name="endWeight">The length of the second handle.</param>
	/// <param name="length">The time between the keys.</param>
	public WeightedPiece(double start, double startSlope, double startWeight, double end, double endSlope, double endWeight, double length)
	{
		double startHandle = Math.Clamp(startWeight, 0, 1) * length;
		double endHandle = Math.Clamp(endWeight, 0, 1) * length;
		times = CubicPolynomial.FromBezier(0, startHandle, length - endHandle, length);
		values = CubicPolynomial.FromBezier(start, start + startHandle * startSlope, end - endHandle * endSlope, end);
	}

	public override double Evaluate(double time) => values.Evaluate(FindPlace(time));

	public override (double Min, double Max) GetRange(double from, double to) => values.GetRange(FindPlace(from), FindPlace(to));

	public override IEnumerable<double> FindCrossings(double value, double from, double to)
	{
		return values.FindCrossings(value, FindPlace(from), FindPlace(to)).Select(times.Evaluate);
	}

	/// <summary>
	/// Finds the way along the curve, from 0 to 1, that belongs to a time. The time never goes back along the curve.
	/// </summary>
	private double FindPlace(double time)
	{
		if (time <= 0)
		{
			return 0;
		}
		return time >= times.Evaluate(1) ? 1 : times.FindCrossing(time, 0, 1);
	}
}
