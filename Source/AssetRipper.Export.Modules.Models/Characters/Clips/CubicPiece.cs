namespace AssetRipper.Export.Modules.Models.Characters.Clips;

/// <summary>
/// A piece whose value is a polynomial of the time. Lines and constant values are polynomials as well.
/// </summary>
internal sealed class CubicPiece(CubicPolynomial polynomial) : CurvePiece
{
	/// <summary>
	/// A piece that keeps one value.
	/// </summary>
	public static CubicPiece Constant(double value) => new(new CubicPolynomial(0, 0, 0, value));

	/// <summary>
	/// A straight line.
	/// </summary>
	public static CubicPiece Line(double start, double end, double length) => new(new CubicPolynomial(0, 0, (end - start) / length, start));

	public override double Evaluate(double time) => polynomial.Evaluate(time);

	public override (double Min, double Max) GetRange(double from, double to) => polynomial.GetRange(from, to);

	public override IEnumerable<double> FindCrossings(double value, double from, double to) => polynomial.FindCrossings(value, from, to);
}
