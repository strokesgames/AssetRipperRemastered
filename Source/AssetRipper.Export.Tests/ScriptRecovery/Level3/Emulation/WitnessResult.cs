namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emulation;

/// <summary>
/// What the witness says about a method.
/// </summary>
internal enum WitnessVerdict
{
	/// <summary>
	/// Every run did the same, and every instruction of the IL code ran.
	/// </summary>
	TheSame,

	/// <summary>
	/// Every run did the same, but some instructions never ran.
	/// </summary>
	PartlyTheSame,

	/// <summary>
	/// Every run ended with the same exception, so little is known about the rest.
	/// </summary>
	AlwaysThrows,

	/// <summary>
	/// Everything is the same in the end, but a call that left the code saw another state of an object.
	/// </summary>
	OtherOrder,

	/// <summary>
	/// A run did something else.
	/// </summary>
	Different,

	/// <summary>
	/// No run came to an end.
	/// </summary>
	NeverFinished,

	/// <summary>
	/// The witness does not know something that the method needs.
	/// </summary>
	NotPossible,
}

/// <summary>
/// The runs of a method.
/// </summary>
internal sealed class WitnessResult
{
	/// <summary>
	/// The runs that came to an end in both versions.
	/// </summary>
	public int Finished { get; set; }

	/// <summary>
	/// Those of them that ended with an exception.
	/// </summary>
	public int Thrown { get; set; }

	/// <summary>
	/// The runs that were stopped, because they took too long.
	/// </summary>
	public int Stopped { get; set; }

	/// <summary>
	/// How often the witness did not know something, for each reason.
	/// </summary>
	public Dictionary<string, int> Unknown { get; } = new(StringComparer.Ordinal);

	/// <summary>
	/// The last thing that the witness did not know, with the place.
	/// </summary>
	public string? LastUnknown { get; private set; }

	/// <summary>
	/// The first difference, or null.
	/// </summary>
	public string? Difference { get; set; }

	/// <summary>
	/// The names of the calls that left the code in the run with the difference, for the machine code and for the IL code.
	/// </summary>
	public (string[] First, string[] Second) DifferentCalls { get; set; } = ([], []);

	/// <summary>
	/// The first call that saw another state, or null.
	/// </summary>
	public string? OtherOrder { get; set; }

	/// <summary>
	/// The number of IL instructions.
	/// </summary>
	public int Instructions { get; set; }

	/// <summary>
	/// The IL instructions that never ran.
	/// </summary>
	public int[] Missing { get; set; } = [];

	/// <summary>
	/// The number of conditional jumps in the machine code that ran.
	/// </summary>
	public int Jumps { get; set; }

	/// <summary>
	/// Those of them that went both ways.
	/// </summary>
	public int BothWays { get; set; }

	/// <summary>
	/// Counts something that the witness does not know.
	/// </summary>
	public void AddUnknown(string reason, string detail)
	{
		Unknown[reason] = Unknown.GetValueOrDefault(reason) + 1;
		LastUnknown = detail;
	}

	/// <summary>
	/// What the runs say.
	/// </summary>
	public WitnessVerdict Verdict => Difference is not null ? WitnessVerdict.Different
		: OtherOrder is not null ? WitnessVerdict.OtherOrder
		: Finished == 0 ? Unknown.Count > 0 ? WitnessVerdict.NotPossible : WitnessVerdict.NeverFinished
		: Thrown == Finished ? WitnessVerdict.AlwaysThrows
		: Missing.Length > 0 ? WitnessVerdict.PartlyTheSame
		: WitnessVerdict.TheSame;
}
