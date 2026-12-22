namespace AssetRipper.Export.Modules.Models.Characters.Clips;

/// <summary>
/// The part of a <see cref="ScalarCurve"/> from one key to the next. Times start at 0 at the first of the two keys.
/// </summary>
internal abstract class CurvePiece
{
	public abstract double Evaluate(double time);

	/// <summary>
	/// The exact lowest and highest value between two times.
	/// </summary>
	public abstract (double Min, double Max) GetRange(double from, double to);

	/// <summary>
	/// The times between two others at which the piece passes through a value.
	/// </summary>
	public abstract IEnumerable<double> FindCrossings(double value, double from, double to);
}
