namespace AssetRipper.Export.Modules.Models.Characters.Clips;

/// <summary>
/// The function <c>((A * x + B) * x + C) * x + D</c>, which is what nearly every segment of an animation curve is.
/// </summary>
internal readonly record struct CubicPolynomial(double A, double B, double C, double D)
{
	/// <summary>
	/// Enough to halve any interval of curve times down to the precision of the numbers.
	/// </summary>
	private const int BisectionCount = 60;

	/// <summary>
	/// The curve through two keys whose slopes at the keys are known.
	/// </summary>
	/// <param name="start">The value at 0.</param>
	/// <param name="startSlope">The slope at 0.</param>
	/// <param name="end">The value at <paramref name="length"/>.</param>
	/// <param name="endSlope">The slope at <paramref name="length"/>.</param>
	/// <param name="length">The distance between the keys, which is more than 0.</param>
	public static CubicPolynomial FromSlopes(double start, double startSlope, double end, double endSlope, double length)
	{
		double secant = (end - start) / length;
		return new CubicPolynomial(
			(startSlope + endSlope - 2 * secant) / (length * length),
			(3 * secant - 2 * startSlope - endSlope) / length,
			startSlope,
			start);
	}

	/// <summary>
	/// One coordinate of a Bezier curve, as a function of the way along the curve from 0 to 1.
	/// </summary>
	public static CubicPolynomial FromBezier(double start, double firstHandle, double secondHandle, double end)
	{
		return new CubicPolynomial(
			end - start + 3 * (firstHandle - secondHandle),
			3 * (start - 2 * firstHandle + secondHandle),
			3 * (firstHandle - start),
			start);
	}

	public double Evaluate(double x) => ((A * x + B) * x + C) * x + D;

	/// <summary>
	/// The exact lowest and highest value between two places.
	/// </summary>
	public (double Min, double Max) GetRange(double from, double to)
	{
		double first = Evaluate(from);
		double last = Evaluate(to);
		double min = Math.Min(first, last);
		double max = Math.Max(first, last);
		Span<double> turningPoints = stackalloc double[2];
		foreach (double turningPoint in turningPoints[..GetTurningPoints(from, to, turningPoints)])
		{
			double value = Evaluate(turningPoint);
			min = Math.Min(min, value);
			max = Math.Max(max, value);
		}
		return (min, max);
	}

	/// <summary>
	/// The places between two others where the function passes through a value.
	/// </summary>
	public IEnumerable<double> FindCrossings(double value, double from, double to)
	{
		double[] places = new double[2];
		int count = GetTurningPoints(from, to, places);
		double start = from;
		foreach (double end in places.Take(count).Append(to))
		{
			// There is at most one crossing between two turning points.
			if (Evaluate(start) < value != Evaluate(end) < value)
			{
				yield return FindCrossing(value, start, end);
			}
			start = end;
		}
	}

	/// <summary>
	/// Finds the only place between two others where the function passes through a value.
	/// </summary>
	public double FindCrossing(double value, double from, double to)
	{
		bool startsBelow = Evaluate(from) < value;
		for (int i = 0; i < BisectionCount; i++)
		{
			double middle = (from + to) / 2;
			if (Evaluate(middle) < value == startsBelow)
			{
				from = middle;
			}
			else
			{
				to = middle;
			}
		}
		return to;
	}

	/// <summary>
	/// Finds the places strictly between two others where the slope is 0, in ascending order.
	/// </summary>
	private int GetTurningPoints(double from, double to, Span<double> result)
	{
		// The slope is a * x * x + 2 * b * x + c.
		double a = 3 * A;
		double b = B;
		double c = C;
		double discriminant = b * b - a * c;
		if (!(discriminant >= 0))
		{
			return 0;
		}

		// This form of the solution does not subtract nearly equal numbers. Without a solution, a division by 0 gives a place
		// that is not between the two others.
		double q = -(b + Math.CopySign(Math.Sqrt(discriminant), b));
		double first = q / a;
		double second = c / q;
		if (first > second)
		{
			(first, second) = (second, first);
		}

		int count = 0;
		if (first > from && first < to)
		{
			result[count++] = first;
		}
		if (second > from && second < to && second != first)
		{
			result[count++] = second;
		}
		return count;
	}
}
