using AssetRipper.Export;

namespace AssetRipper.Export.Tests.ExportControls;

internal class ExportControlTests
{
	private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

	[Test]
	public async Task NewControlRunsAndCheckpointsReturnImmediately()
	{
		using ExportControl control = new();
		control.Checkpoint();
		ExportControlSnapshot snapshot = control.GetSnapshot();
		using (Assert.Multiple())
		{
			await Assert.That(snapshot.State).IsEqualTo(ExportControlState.Running);
			await Assert.That(snapshot.IsWaiting).IsFalse();
			await Assert.That(control.IsCancellationRequested).IsFalse();
		}
	}

	[Test]
	public async Task PauseBlocksTheCheckpointUntilResume()
	{
		using ExportControl control = new();
		await Assert.That(control.Pause()).IsTrue();

		Task checkpoint = Task.Run(control.Checkpoint);
		await WaitUntil(() => control.GetSnapshot().IsWaiting);
		await Task.Delay(50);
		await Assert.That(checkpoint.IsCompleted).IsFalse().Because("a paused checkpoint must block");

		await Assert.That(control.Resume()).IsTrue();
		await checkpoint.WaitAsync(Timeout);
		using (Assert.Multiple())
		{
			await Assert.That(control.State).IsEqualTo(ExportControlState.Running);
			await Assert.That(control.GetSnapshot().IsWaiting).IsFalse();
		}
	}

	[Test]
	public async Task ResumedExportContinuesThroughLaterCheckpoints()
	{
		using ExportControl control = new();
		control.Pause();
		Task checkpoint = Task.Run(control.Checkpoint);
		await WaitUntil(() => control.GetSnapshot().IsWaiting);
		control.Resume();
		await checkpoint.WaitAsync(Timeout);

		await Assert.That(() => Task.Run(() =>
		{
			control.Checkpoint();
			control.Checkpoint();
		}).WaitAsync(Timeout)).ThrowsNothing();
	}

	[Test]
	public async Task CancelUnblocksAPausedCheckpointAndThrows()
	{
		using ExportControl control = new();
		control.Pause();
		Task checkpoint = Task.Run(control.Checkpoint);
		await WaitUntil(() => control.GetSnapshot().IsWaiting);

		await Assert.That(control.Cancel()).IsTrue();
		await Assert.ThrowsAsync<OperationCanceledException>(() => checkpoint.WaitAsync(Timeout));
		using (Assert.Multiple())
		{
			await Assert.That(control.State).IsEqualTo(ExportControlState.Cancelling);
			await Assert.That(control.IsCancellationRequested).IsTrue();
			await Assert.That(control.CancellationToken.IsCancellationRequested).IsTrue();
		}
	}

	[Test]
	public async Task CheckpointThrowsOnceCancelled()
	{
		using ExportControl control = new();
		control.Cancel();
		await Assert.ThrowsAsync<OperationCanceledException>(() => Task.Run(control.Checkpoint));
		// Every later checkpoint throws too, so the export cannot continue past a cancel.
		await Assert.ThrowsAsync<OperationCanceledException>(() => Task.Run(control.Checkpoint));
	}

	[Test]
	public async Task PauseAndResumeAreIdempotent()
	{
		using ExportControl control = new();
		using (Assert.Multiple())
		{
			await Assert.That(control.Resume()).IsFalse().Because("a running export cannot be resumed");
			await Assert.That(control.Pause()).IsTrue();
			await Assert.That(control.Pause()).IsFalse();
			await Assert.That(control.State).IsEqualTo(ExportControlState.Paused);
			await Assert.That(control.Resume()).IsTrue();
			await Assert.That(control.Resume()).IsFalse();
			await Assert.That(control.State).IsEqualTo(ExportControlState.Running);
		}
	}

	[Test]
	public async Task CancelIsIdempotentAndCannotBeUndone()
	{
		using ExportControl control = new();
		using (Assert.Multiple())
		{
			await Assert.That(control.Cancel()).IsTrue();
			await Assert.That(control.Cancel()).IsFalse();
			await Assert.That(control.Pause()).IsFalse();
			await Assert.That(control.Resume()).IsFalse();
			await Assert.That(control.TryComplete()).IsFalse().Because("a cancelled export must not be treated as finished");
			await Assert.That(control.State).IsEqualTo(ExportControlState.Cancelling);
		}
	}

	[Test]
	public async Task CancelAfterCompletionIsANoOp()
	{
		using ExportControl control = new();
		await Assert.That(control.TryComplete()).IsTrue();
		using (Assert.Multiple())
		{
			await Assert.That(control.Cancel()).IsFalse();
			await Assert.That(control.Pause()).IsFalse();
			await Assert.That(control.Resume()).IsFalse();
			await Assert.That(control.TryComplete()).IsTrue();
			await Assert.That(control.State).IsEqualTo(ExportControlState.Completed);
			await Assert.That(control.IsCancellationRequested).IsFalse();
		}
		await Assert.That(() => control.Checkpoint()).ThrowsNothing();
	}

	[Test]
	public async Task CompletingReleasesAPausedCheckpoint()
	{
		using ExportControl control = new();
		control.Pause();
		Task checkpoint = Task.Run(control.Checkpoint);
		await WaitUntil(() => control.GetSnapshot().IsWaiting);

		await Assert.That(control.TryComplete()).IsTrue();
		await Assert.That(() => checkpoint.WaitAsync(Timeout)).ThrowsNothing();
	}

	[Test]
	public async Task StepFinishedReportsProgressBeforeItsCheckpoint()
	{
		using ExportControl control = new();
		List<(int Current, int Total)> reports = [];
		control.ProgressReported += (current, total) =>
		{
			reports.Add((current, total));
			if (current == 2)
			{
				control.Pause();
			}
		};
		control.SetPhase("Exporting assets");

		control.StepFinished(0, 3);
		Task second = Task.Run(() => control.StepFinished(1, 3));
		await WaitUntil(() => control.GetSnapshot().IsWaiting);
		ExportControlSnapshot paused = control.GetSnapshot();
		control.Resume();
		await second.WaitAsync(Timeout);

		using (Assert.Multiple())
		{
			await Assert.That(paused.State).IsEqualTo(ExportControlState.Paused);
			await Assert.That(paused.Phase).IsEqualTo("Exporting assets");
			await Assert.That(paused.Current).IsEqualTo(2).Because("the pause takes effect right after the reported item");
			await Assert.That(paused.Total).IsEqualTo(3);
			await Assert.That(reports.Count).IsEqualTo(2);
			await Assert.That(reports[0]).IsEqualTo((1, 3));
			await Assert.That(reports[1]).IsEqualTo((2, 3));
		}
	}

	[Test]
	public async Task RequestsAfterDisposeAreIgnored()
	{
		ExportControl control = new();
		control.Dispose();
		control.Dispose();
		using (Assert.Multiple())
		{
			await Assert.That(control.Pause()).IsFalse();
			await Assert.That(control.Resume()).IsFalse();
			await Assert.That(control.Cancel()).IsFalse();
			await Assert.That(control.State).IsEqualTo(ExportControlState.Completed);
		}
	}

	private static async Task WaitUntil(Func<bool> condition)
	{
		DateTime deadline = DateTime.UtcNow + Timeout;
		while (!condition())
		{
			if (DateTime.UtcNow > deadline)
			{
				throw new TimeoutException("The condition was not met in time.");
			}
			await Task.Delay(5);
		}
	}
}
