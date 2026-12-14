namespace AssetRipper.Export;

/// <summary>
/// The state of an <see cref="ExportControl"/>.
/// </summary>
public enum ExportControlState
{
	/// <summary>
	/// The export runs, and its checkpoints return immediately.
	/// </summary>
	Running,
	/// <summary>
	/// A pause was requested. The export stops at its next checkpoint until it is resumed or cancelled.
	/// </summary>
	Paused,
	/// <summary>
	/// A cancel was requested. The export's next checkpoint throws <see cref="OperationCanceledException"/>.
	/// </summary>
	Cancelling,
	/// <summary>
	/// The export finished. Pause, resume and cancel requests are ignored.
	/// </summary>
	Completed,
}
