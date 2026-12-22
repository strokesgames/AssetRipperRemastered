namespace AssetRipper.Export.Modules.Models.Characters.Clips;

/// <summary>
/// One number of a clip, for example the x of a position, as the exact function of the time that Unity evaluates.
/// </summary>
/// <remarks>
/// Times are in seconds from the start of the clip. The value can jump at a key: <see cref="Evaluate"/> gives the value from the
/// key on, <see cref="EvaluateBefore"/> the one that is reached right before it. Before the first piece, the curve has the first
/// value of that piece.
/// </remarks>
internal sealed class ScalarCurve
{
	private readonly float[] starts;
	private readonly CurvePiece[] pieces;

	/// <param name="starts">The time at which each piece starts, each one later than the one before.</param>
	/// <param name="pieces">The pieces. The last one has no end.</param>
	public ScalarCurve(IEnumerable<float> starts, IEnumerable<CurvePiece> pieces)
	{
		this.starts = starts.ToArray();
		this.pieces = pieces.ToArray();
		if (this.pieces.Length == 0 || this.pieces.Length != this.starts.Length)
		{
			throw new ArgumentException($"A curve needs at least one piece and one start for each piece, not {this.starts.Length} starts and {this.pieces.Length} pieces.", nameof(starts));
		}
		for (int i = 0; i < this.starts.Length; i++)
		{
			if (float.IsNaN(this.starts[i]) || (i > 0 && this.starts[i] <= this.starts[i - 1]))
			{
				throw new ArgumentException($"The start {this.starts[i]} of piece {i} is not valid.", nameof(starts));
			}
		}
	}

	/// <summary>
	/// A curve that keeps one value all the time.
	/// </summary>
	public static ScalarCurve Constant(float value) => new([0], [CubicPiece.Constant(value)]);

	public float Evaluate(float time)
	{
		int index = Find(time);
		return (float)pieces[index].Evaluate(GetTimeInPiece(index, time));
	}

	/// <summary>
	/// The value that the curve reaches right before a time.
	/// </summary>
	public float EvaluateBefore(float time)
	{
		int index = FindBefore(time);
		return (float)pieces[index].Evaluate(GetTimeInPiece(index, time));
	}

	/// <summary>
	/// The exact lowest and highest value from one time until right before another one.
	/// </summary>
	public (double Min, double Max) GetRange(float from, float to)
	{
		double min = double.PositiveInfinity;
		double max = double.NegativeInfinity;
		int last = FindBefore(to);
		for (int i = Find(from); i <= last; i++)
		{
			(double pieceMin, double pieceMax) = pieces[i].GetRange(GetTimeInPiece(i, from), GetTimeInPiece(i, GetEnd(i, to)));
			min = Math.Min(min, pieceMin);
			max = Math.Max(max, pieceMax);
		}
		return (min, max);
	}

	/// <summary>
	/// Adds the times of the keys between the start of the clip and a time.
	/// </summary>
	public void AddKeyTimes(float end, ISet<float> times)
	{
		foreach (float start in starts)
		{
			if (start > 0 && start < end)
			{
				times.Add(start);
			}
		}
	}

	/// <summary>
	/// Adds the times between the start of the clip and a time at which the curve passes through a value.
	/// </summary>
	public void AddCrossings(double value, float end, ISet<float> times)
	{
		int last = FindBefore(end);
		for (int i = Find(0); i <= last; i++)
		{
			foreach (double crossing in pieces[i].FindCrossings(value, GetTimeInPiece(i, 0), GetTimeInPiece(i, GetEnd(i, end))))
			{
				float time = (float)(starts[i] + crossing);
				if (time > 0 && time < end)
				{
					times.Add(time);
				}
			}
		}
	}

	private int Find(float time)
	{
		int index = Array.BinarySearch(starts, time);
		return index >= 0 ? index : Math.Max(~index - 1, 0);
	}

	private int FindBefore(float time)
	{
		int index = Find(time);
		return index > 0 && starts[index] == time ? index - 1 : index;
	}

	private float GetEnd(int index, float end) => index < starts.Length - 1 ? Math.Min(starts[index + 1], end) : end;

	private double GetTimeInPiece(int index, float time) => Math.Max((double)time - starts[index], 0);
}
