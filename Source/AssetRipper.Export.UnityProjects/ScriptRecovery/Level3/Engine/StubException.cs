namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

/// <summary>
/// Thrown by any part of the engine when a method must stay a stub.
/// </summary>
/// <remarks>
/// Only <see cref="NativeBodyEngine"/> catches it. A part that swallows it and carries on would turn "not proven" into "assumed",
/// so a lookup that can legitimately fail returns null instead, and its caller decides which reason that is.
/// </remarks>
internal sealed class StubException : Exception
{
	/// <summary>
	/// The reason for the report.
	/// </summary>
	public StubReason Reason { get; }

	/// <summary>
	/// What exactly was found, for example a mnemonic or a member name, or null. It must be the same on every run.
	/// </summary>
	public string? Detail { get; }

	public StubException(StubReason reason, string? detail = null)
		: base(detail is null ? StubReasons.GetText(reason) : $"{StubReasons.GetText(reason)}: {detail}")
	{
		Reason = reason;
		Detail = detail;
	}
}
