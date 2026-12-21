namespace AssetRipper.Export;

/// <summary>
/// Decides whether an export can go on after one of its collections threw an exception.
/// </summary>
/// <remarks>
/// Without this, one asset that cannot be exported ends the export, and every collection after it is lost.
/// </remarks>
public static class ExportFailure
{
	private const int WindowsHandleDiskFull = unchecked((int)0x80070027);
	private const int WindowsDiskFull = unchecked((int)0x80070070);
	private const int UnixNoSpaceLeft = 28;

	/// <summary>
	/// Whether the exception concerns only the collection that threw it.
	/// </summary>
	/// <remarks>
	/// A cancelled export has to stop, and every later collection would fail as well when the memory or the disk is full.
	/// </remarks>
	public static bool IsLimitedToOneCollection(Exception exception)
	{
		return exception is not (OperationCanceledException or OutOfMemoryException) && !IsDiskFull(exception);
	}

	private static bool IsDiskFull(Exception exception)
	{
		return exception is IOException && exception.HResult is WindowsHandleDiskFull or WindowsDiskFull or UnixNoSpaceLeft;
	}
}
