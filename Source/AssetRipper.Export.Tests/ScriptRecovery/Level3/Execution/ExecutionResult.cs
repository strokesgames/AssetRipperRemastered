namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Execution;

/// <summary>
/// What happened when a method of two builds ran.
/// </summary>
internal sealed class ExecutionResult
{
	/// <summary>
	/// The runs that came to an end in both builds.
	/// </summary>
	public int Finished { get; set; }

	/// <summary>
	/// The runs that ended with an exception, a part of <see cref="Finished"/>.
	/// </summary>
	public int Thrown { get; set; }

	/// <summary>
	/// The runs that were stopped because of an endless loop or recursion, or because there was no memory left.
	/// </summary>
	public int Unfinished { get; set; }

	/// <summary>
	/// The runs that did not start, because there are no values of some type.
	/// </summary>
	public int Unsupported { get; set; }

	/// <summary>
	/// The blocks of the first body that never ran. The runs say nothing about them.
	/// </summary>
	public int[] FirstMissing { get; set; } = [];

	/// <summary>
	/// The blocks of the second body that never ran.
	/// </summary>
	public int[] SecondMissing { get; set; } = [];

	/// <summary>
	/// The first difference, or null.
	/// </summary>
	public string? Difference { get; set; }

	/// <summary>
	/// The backward jumps and calls of all runs in both builds.
	/// </summary>
	public long Steps { get; set; }

	/// <summary>
	/// What the runs say.
	/// </summary>
	public ExecutionVerdict Verdict
	{
		get
		{
			if (Difference is not null)
			{
				return ExecutionVerdict.Different;
			}
			if (Finished == 0)
			{
				return Unfinished > 0 ? ExecutionVerdict.NeverFinished : ExecutionVerdict.NeverStarted;
			}
			if (Finished == Thrown)
			{
				return ExecutionVerdict.AlwaysThrows;
			}
			return FirstMissing.Length + SecondMissing.Length > 0 ? ExecutionVerdict.PartlyTheSame : ExecutionVerdict.TheSame;
		}
	}
}
