namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Execution;

/// <summary>
/// What runs say about two versions of a method. Only <see cref="TheSame"/> is good news.
/// </summary>
internal enum ExecutionVerdict
{
	/// <summary>
	/// Every run did the same, and every part of both versions ran.
	/// </summary>
	TheSame,

	/// <summary>
	/// Every run did the same, but some parts of the code never ran.
	/// </summary>
	PartlyTheSame,

	/// <summary>
	/// Every run ended with the same exception, so nothing is known about the code behind it.
	/// </summary>
	AlwaysThrows,

	/// <summary>
	/// No run came to an end.
	/// </summary>
	NeverFinished,

	/// <summary>
	/// There are no values for the arguments, or no object to run on.
	/// </summary>
	NeverStarted,

	/// <summary>
	/// The body could not be put into the original assembly.
	/// </summary>
	NotMoved,

	/// <summary>
	/// A run did something else.
	/// </summary>
	Different,
}
