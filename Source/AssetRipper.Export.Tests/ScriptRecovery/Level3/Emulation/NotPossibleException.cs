namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emulation;

/// <summary>
/// The witness does not know what happens next. It says so and never guesses.
/// </summary>
/// <param name="reason">What it does not know. The same cause always gives the same text, so that reasons can be counted.</param>
/// <param name="detail">Where it was, or null.</param>
internal sealed class NotPossibleException(string reason, string? detail = null) : Exception(detail is null ? reason : $"{reason} ({detail})")
{
	/// <summary>
	/// What the witness does not know.
	/// </summary>
	public string Reason => reason;
}
