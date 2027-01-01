namespace AssetRipper.Import.Skipping;

/// <summary>
/// Decides whether the work can go on after one asset, file or step threw an exception.
/// </summary>
public static class SkippableFailure
{
	private const int WindowsHandleDiskFull = unchecked((int)0x80070027);
	private const int WindowsDiskFull = unchecked((int)0x80070070);
	private const int UnixNoSpaceLeft = 28;

	/// <summary>
	/// Whether the exception concerns only the thing that was being worked on when it was thrown.
	/// </summary>
	/// <remarks>
	/// A cancelled job has to stop, and everything after it would fail as well when the memory or the disk is full.
	/// A failed assertion is a bug in the program, not in the game's files. The decompiler and other libraries wrap such an exception
	/// in one of their own, so the inner ones count as well.
	/// </remarks>
	public static bool IsSkippable(Exception exception)
	{
		return exception switch
		{
			OperationCanceledException or OutOfMemoryException => false,
			AggregateException aggregate => aggregate.InnerExceptions.All(IsSkippable),
			_ => !IsDiskFull(exception) && !IsFailedAssertion(exception) && (exception.InnerException is null || IsSkippable(exception.InnerException)),
		};
	}

	private static bool IsDiskFull(Exception exception)
	{
		return exception is IOException && exception.HResult is WindowsHandleDiskFull or WindowsDiskFull or UnixNoSpaceLeft;
	}

	/// <summary>
	/// Whether a test framework turned a failed <see cref="System.Diagnostics.Debug.Assert(bool)"/> into this exception.
	/// </summary>
	/// <remarks>
	/// Outside of tests, a failed assertion ends a Debug build at once, and a Release build has no assertions.
	/// </remarks>
	private static bool IsFailedAssertion(Exception exception)
	{
#if DEBUG
		return exception.StackTrace is { } trace
			&& (trace.Contains("System.Diagnostics.Debug.Assert", StringComparison.Ordinal) || trace.Contains("System.Diagnostics.Debug.Fail", StringComparison.Ordinal));
#else
		return false;
#endif
	}
}
