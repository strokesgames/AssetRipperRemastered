using AssetRipper.Import.Skipping;

namespace AssetRipper.Export;

/// <summary>
/// Lets other threads pause, resume or cancel a running export, and reports the export's progress.
/// </summary>
/// <remarks>
/// The export calls <see cref="Checkpoint"/> at safe points, such as between export collections and between post-exporters.
/// A checkpoint blocks without spinning while the export is paused, and throws <see cref="OperationCanceledException"/> once
/// the export is cancelled, so the export only ever stops where every file it has written is complete.
/// An export that is not given a control runs exactly as it did before this type existed.
/// </remarks>
public sealed class ExportControl : IDisposable
{
	private readonly Lock gate = new();
	private readonly ManualResetEventSlim resumed = new(true);
	private readonly CancellationTokenSource cancellation = new();
	private ExportControlState state = ExportControlState.Running;
	private bool waiting;
	private bool disposed;
	private string phase = "";
	private int current;
	private int total;
	private int failed;
	private int attempted;

	/// <summary>
	/// Raised on the exporting thread after <see cref="ReportProgress(int, int)"/>, with the finished and total item counts.
	/// </summary>
	/// <remarks>
	/// Handlers run before the checkpoint that follows the progress report, so a pause or cancel requested by a handler
	/// takes effect immediately after the reported item.
	/// </remarks>
	public event Action<int, int>? ProgressReported;

	/// <summary>
	/// The requested state of the export.
	/// </summary>
	public ExportControlState State
	{
		get
		{
			lock (gate)
			{
				return state;
			}
		}
	}

	/// <summary>
	/// What the export left out so far, or null before the export starts. It is set by the exporting thread.
	/// </summary>
	public SkipReport? Skipped
	{
		get
		{
			lock (gate)
			{
				return field;
			}
		}
		set
		{
			lock (gate)
			{
				field = value;
			}
		}
	}

	/// <summary>
	/// True once a cancel was requested.
	/// </summary>
	public bool IsCancellationRequested => State == ExportControlState.Cancelling;

	/// <summary>
	/// Cancelled when the export is cancelled, for export steps that can stop cooperatively inside long operations.
	/// </summary>
	public CancellationToken CancellationToken => cancellation.Token;

	/// <summary>
	/// Requests a pause. The export stops at its next checkpoint.
	/// </summary>
	/// <returns>True if the export was running and is now paused; false if the request was ignored.</returns>
	public bool Pause()
	{
		lock (gate)
		{
			if (state != ExportControlState.Running)
			{
				return false;
			}
			state = ExportControlState.Paused;
			resumed.Reset();
			return true;
		}
	}

	/// <summary>
	/// Resumes a paused export from the checkpoint where it stopped.
	/// </summary>
	/// <returns>True if the export was paused and now runs again; false if the request was ignored.</returns>
	public bool Resume()
	{
		lock (gate)
		{
			if (state != ExportControlState.Paused)
			{
				return false;
			}
			state = ExportControlState.Running;
			resumed.Set();
			return true;
		}
	}

	/// <summary>
	/// Requests a cancel. The next checkpoint throws <see cref="OperationCanceledException"/>, including one that is waiting while paused.
	/// </summary>
	/// <returns>True if the export was running or paused and is now cancelling; false if the request was ignored.</returns>
	public bool Cancel()
	{
		lock (gate)
		{
			if (state is not (ExportControlState.Running or ExportControlState.Paused))
			{
				return false;
			}
			state = ExportControlState.Cancelling;
			// Cancelling inside the lock keeps a concurrent Dispose from disposing the source first.
			// Token callbacks run on this thread, and the lock is reentrant, so a callback that uses this control cannot deadlock.
			cancellation.Cancel();
			return true;
		}
	}

	/// <summary>
	/// Marks the export as finished, so later pause, resume and cancel requests are ignored.
	/// </summary>
	/// <returns>True if the export is now completed; false if a cancel was requested first.</returns>
	public bool TryComplete()
	{
		lock (gate)
		{
			if (state == ExportControlState.Cancelling)
			{
				return false;
			}
			if (state != ExportControlState.Completed)
			{
				state = ExportControlState.Completed;
				resumed.Set();
			}
			return true;
		}
	}

	/// <summary>
	/// Called by the export at a safe point. Blocks while the export is paused.
	/// </summary>
	/// <exception cref="OperationCanceledException">The export was cancelled.</exception>
	public void Checkpoint()
	{
		CancellationToken token = cancellation.Token;
		token.ThrowIfCancellationRequested();
		if (!resumed.IsSet)
		{
			SetWaiting(true);
			try
			{
				resumed.Wait(token);
			}
			finally
			{
				SetWaiting(false);
			}
		}
		token.ThrowIfCancellationRequested();
	}

	/// <summary>
	/// Records that the item at <paramref name="index"/> of <paramref name="count"/> items is finished, then calls <see cref="Checkpoint"/>.
	/// </summary>
	/// <remarks>
	/// The signature matches the exporters' progress events, so this method can be subscribed to them directly.
	/// </remarks>
	/// <param name="index">The zero-based index of the finished item.</param>
	/// <param name="count">The number of items.</param>
	public void StepFinished(int index, int count)
	{
		ReportProgress(index + 1, count);
		Checkpoint();
	}

	/// <summary>
	/// Records the progress of the current phase.
	/// </summary>
	/// <param name="current">The number of finished items.</param>
	/// <param name="total">The number of items, or 0 when it is not known.</param>
	public void ReportProgress(int current, int total)
	{
		lock (gate)
		{
			this.current = current;
			this.total = total;
		}
		ProgressReported?.Invoke(current, total);
	}

	/// <summary>
	/// Records how many export collections threw an exception. The counts are kept when the phase or its progress changes.
	/// </summary>
	/// <param name="failed">The number of collections that threw so far.</param>
	/// <param name="attempted">The number of collections the export tries to write.</param>
	public void ReportFailures(int failed, int attempted)
	{
		lock (gate)
		{
			this.failed = failed;
			this.attempted = attempted;
		}
	}

	/// <summary>
	/// Records the description of the current export step. The progress counts are kept.
	/// </summary>
	/// <param name="phase">A short description, such as "Exporting assets".</param>
	public void SetPhase(string phase)
	{
		lock (gate)
		{
			this.phase = phase;
		}
	}

	/// <summary>
	/// Gets the state and progress at one moment.
	/// </summary>
	public ExportControlSnapshot GetSnapshot()
	{
		lock (gate)
		{
			return new ExportControlSnapshot(state, waiting, phase, current, total, failed, attempted);
		}
	}

	/// <summary>
	/// Completes the control and releases its wait handles. Call it only after the export has stopped.
	/// </summary>
	public void Dispose()
	{
		lock (gate)
		{
			if (disposed)
			{
				return;
			}
			disposed = true;
			if (state != ExportControlState.Cancelling)
			{
				state = ExportControlState.Completed;
			}
			resumed.Dispose();
			cancellation.Dispose();
		}
	}

	private void SetWaiting(bool value)
	{
		lock (gate)
		{
			waiting = value;
		}
	}
}
