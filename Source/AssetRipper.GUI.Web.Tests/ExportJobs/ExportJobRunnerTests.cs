using AssetRipper.GUI.Web.ExportJobs;

namespace AssetRipper.GUI.Web.Tests.ExportJobs;

/// <summary>
/// Tests <see cref="ExportJobRunner"/> with fake exports that write files into the staging folder.
/// </summary>
/// <remarks>
/// Every test uses its own runner, so they can run in parallel.
/// </remarks>
internal class ExportJobRunnerTests
{
	private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

	[Test]
	public async Task NewRunnerIsIdleAndIgnoresControlRequests()
	{
		ExportJobRunner runner = new();
		using (Assert.Multiple())
		{
			await Assert.That(runner.GetStatus().State).IsEqualTo(ExportJobState.Idle);
			await Assert.That(runner.GetStatus().Id).IsEqualTo(0);
			await Assert.That(runner.Pause().State).IsEqualTo(ExportJobState.Idle);
			await Assert.That(runner.Resume().State).IsEqualTo(ExportJobState.Idle);
			await Assert.That(runner.Cancel().State).IsEqualTo(ExportJobState.Idle);
		}
	}

	[Test]
	public async Task StatusFollowsPauseResumeAndSuccess()
	{
		ExportJobRunner runner = new();
		using TempFolder temp = new(nameof(StatusFollowsPauseResumeAndSuccess));
		string destination = Path.Combine(temp.FullName, "Export");
		using ManualResetEventSlim started = new();
		using ManualResetEventSlim proceed = new();
		string? stagingPath = null;

		Task<ExportJobStatus> run = runner.RunAsync(destination, (control, staging) =>
		{
			stagingPath = staging;
			control.SetPhase("Writing");
			control.ReportProgress(0, 2);
			started.Set();
			proceed.Wait(Timeout);
			File.WriteAllText(Path.Combine(staging, "first.txt"), "1");
			control.StepFinished(0, 2);
			File.WriteAllText(Path.Combine(staging, "second.txt"), "2");
			control.StepFinished(1, 2);
		});

		await WaitUntil(() => started.IsSet);
		ExportJobStatus running = runner.GetStatus();
		ExportJobStatus pausing = runner.Pause();
		proceed.Set();
		await WaitUntil(() => runner.GetStatus().State == ExportJobState.Paused);
		ExportJobStatus paused = runner.GetStatus();
		bool secondWrittenWhilePaused = File.Exists(Path.Combine(stagingPath!, "second.txt"));
		ExportJobStatus resumed = runner.Resume();
		ExportJobStatus final = await run.WaitAsync(Timeout);

		using (Assert.Multiple())
		{
			await Assert.That(running.Id).IsEqualTo(1);
			await Assert.That(running.State).IsEqualTo(ExportJobState.Running);
			await Assert.That(running.Phase).IsEqualTo("Writing");
			await Assert.That(running.Total).IsEqualTo(2);
			await Assert.That(running.Destination).IsEqualTo(destination);
			await Assert.That(pausing.State).IsEqualTo(ExportJobState.Pausing).Because("the export has not reached a checkpoint yet");
			await Assert.That(paused.Current).IsEqualTo(1);
			await Assert.That(secondWrittenWhilePaused).IsFalse();
			await Assert.That(resumed.State).IsNotEqualTo(ExportJobState.Paused);
			await Assert.That(final.Id).IsEqualTo(1);
			await Assert.That(final.State).IsEqualTo(ExportJobState.Succeeded);
			await Assert.That(final.Current).IsEqualTo(2);
			await Assert.That(final.Message).Contains(destination);
			await Assert.That(runner.GetStatus()).IsEqualTo(final).Because("the outcome stays visible after the job");
			await Assert.That(File.ReadAllText(Path.Combine(destination, "first.txt"))).IsEqualTo("1");
			await Assert.That(File.ReadAllText(Path.Combine(destination, "second.txt"))).IsEqualTo("2");
			await Assert.That(temp.ListEntries()).IsEqualTo("Export");
		}
	}

	[Test]
	public async Task OnlyOneJobRunsAtATime()
	{
		ExportJobRunner runner = new();
		using TempFolder temp = new(nameof(OnlyOneJobRunsAtATime));
		string first = Path.Combine(temp.FullName, "First");
		string second = Path.Combine(temp.FullName, "Second");
		using ManualResetEventSlim started = new();
		using ManualResetEventSlim proceed = new();
		bool secondExportRan = false;

		Task<ExportJobStatus> run = runner.RunAsync(first, (control, staging) =>
		{
			started.Set();
			proceed.Wait(Timeout);
		});
		await WaitUntil(() => started.IsSet);
		ExportJobStatus rejected = await runner.RunAsync(second, (control, staging) => secondExportRan = true).WaitAsync(Timeout);
		ExportJobStatus during = runner.GetStatus();
		proceed.Set();
		ExportJobStatus final = await run.WaitAsync(Timeout);
		ExportJobStatus next = await runner.RunAsync(second, (control, staging) => { }).WaitAsync(Timeout);

		using (Assert.Multiple())
		{
			await Assert.That(rejected.State).IsEqualTo(ExportJobState.Rejected);
			await Assert.That(rejected.Id).IsEqualTo(0);
			await Assert.That(rejected.Message).Contains("already running");
			await Assert.That(secondExportRan).IsFalse();
			await Assert.That(during.Id).IsEqualTo(1);
			await Assert.That(during.State).IsEqualTo(ExportJobState.Running);
			await Assert.That(during.Destination).IsEqualTo(first);
			await Assert.That(final.State).IsEqualTo(ExportJobState.Succeeded);
			await Assert.That(next.Id).IsEqualTo(2);
			await Assert.That(next.State).IsEqualTo(ExportJobState.Succeeded);
			await Assert.That(temp.ListEntries()).IsEqualTo("First|Second");
		}
	}

	[Test]
	public async Task CancelKeepsTheExistingDestinationByteIdentical()
	{
		ExportJobRunner runner = new();
		using TempFolder temp = new(nameof(CancelKeepsTheExistingDestinationByteIdentical));
		string destination = Path.Combine(temp.FullName, "Export");
		Directory.CreateDirectory(Path.Combine(destination, "Assets"));
		File.WriteAllText(Path.Combine(destination, "keep.txt"), "keep");
		File.WriteAllBytes(Path.Combine(destination, "Assets", "data.bin"), [5, 6, 7]);
		string before = TempFolder.Describe(destination);
		using ManualResetEventSlim started = new();
		using ManualResetEventSlim proceed = new();
		bool continuedAfterCancel = false;

		Task<ExportJobStatus> run = runner.RunAsync(destination, (control, staging) =>
		{
			File.WriteAllText(Path.Combine(staging, "keep.txt"), "replaced");
			started.Set();
			proceed.Wait(Timeout);
			control.Checkpoint();
			continuedAfterCancel = true;
		});
		await WaitUntil(() => started.IsSet);
		ExportJobStatus cancelling = runner.Cancel();
		ExportJobStatus cancelledTwice = runner.Cancel();
		proceed.Set();
		ExportJobStatus final = await run.WaitAsync(Timeout);

		using (Assert.Multiple())
		{
			await Assert.That(cancelling.State).IsEqualTo(ExportJobState.Cancelling);
			await Assert.That(cancelledTwice.State).IsEqualTo(ExportJobState.Cancelling);
			await Assert.That(continuedAfterCancel).IsFalse();
			await Assert.That(final.State).IsEqualTo(ExportJobState.Cancelled);
			await Assert.That(TempFolder.Describe(destination)).IsEqualTo(before);
			await Assert.That(temp.ListEntries()).IsEqualTo("Export").Because("the staging folder is deleted");
			await Assert.That(runner.Cancel()).IsEqualTo(final).Because("cancelling a finished job is a no-op");
		}
	}

	[Test]
	public async Task CancelWhilePausedEndsTheJob()
	{
		ExportJobRunner runner = new();
		using TempFolder temp = new(nameof(CancelWhilePausedEndsTheJob));
		string destination = Path.Combine(temp.FullName, "Export");

		Task<ExportJobStatus> run = runner.RunAsync(destination, (control, staging) =>
		{
			File.WriteAllText(Path.Combine(staging, "partial.txt"), "partial");
			control.Pause();
			control.Checkpoint();
		});
		await WaitUntil(() => runner.GetStatus().State == ExportJobState.Paused);
		ExportJobStatus cancelling = runner.Cancel();
		ExportJobStatus final = await run.WaitAsync(Timeout);

		using (Assert.Multiple())
		{
			await Assert.That(cancelling.State).IsEqualTo(ExportJobState.Cancelling);
			await Assert.That(final.State).IsEqualTo(ExportJobState.Cancelled);
			await Assert.That(temp.ListEntries()).IsEqualTo("");
		}
	}

	[Test]
	public async Task CancelDuringTheLastStepStillDiscardsTheExport()
	{
		ExportJobRunner runner = new();
		using TempFolder temp = new(nameof(CancelDuringTheLastStepStillDiscardsTheExport));
		string destination = Path.Combine(temp.FullName, "Export");

		ExportJobStatus final = await runner.RunAsync(destination, (control, staging) =>
		{
			File.WriteAllText(Path.Combine(staging, "complete.txt"), "complete");
			// The export finishes without another checkpoint, so only the runner's last checkpoint sees the cancel.
			control.Cancel();
		}).WaitAsync(Timeout);

		using (Assert.Multiple())
		{
			await Assert.That(final.State).IsEqualTo(ExportJobState.Cancelled);
			await Assert.That(temp.ListEntries()).IsEqualTo("");
		}
	}

	[Test]
	public async Task MissingParentFoldersAreRemovedAfterACancel()
	{
		ExportJobRunner runner = new();
		using TempFolder temp = new(nameof(MissingParentFoldersAreRemovedAfterACancel));
		string destination = Path.Combine(temp.FullName, "Chosen", "AssetRipper_export_20260101_000000");

		ExportJobStatus final = await runner.RunAsync(destination, (control, staging) =>
		{
			File.WriteAllText(Path.Combine(staging, "partial.txt"), "partial");
			control.Cancel();
			control.Checkpoint();
		}).WaitAsync(Timeout);

		using (Assert.Multiple())
		{
			await Assert.That(final.State).IsEqualTo(ExportJobState.Cancelled);
			await Assert.That(temp.ListEntries()).IsEqualTo("");
		}
	}

	[Test]
	public async Task SuccessReplacesTheExistingDestination()
	{
		ExportJobRunner runner = new();
		using TempFolder temp = new(nameof(SuccessReplacesTheExistingDestination));
		string destination = Path.Combine(temp.FullName, "Export");
		Directory.CreateDirectory(destination);
		File.WriteAllText(Path.Combine(destination, "stale.txt"), "stale");

		ExportJobStatus final = await runner.RunAsync(destination, (control, staging) =>
		{
			File.WriteAllText(Path.Combine(staging, "fresh.txt"), "fresh");
		}).WaitAsync(Timeout);

		using (Assert.Multiple())
		{
			await Assert.That(final.State).IsEqualTo(ExportJobState.Succeeded);
			await Assert.That(File.Exists(Path.Combine(destination, "stale.txt"))).IsFalse();
			await Assert.That(File.ReadAllText(Path.Combine(destination, "fresh.txt"))).IsEqualTo("fresh");
			await Assert.That(temp.ListEntries()).IsEqualTo("Export");
		}
	}

	[Test]
	public async Task FailureMovesThePartialOutputIntoPlace()
	{
		ExportJobRunner runner = new();
		using TempFolder temp = new(nameof(FailureMovesThePartialOutputIntoPlace));
		string destination = Path.Combine(temp.FullName, "Export");
		Directory.CreateDirectory(destination);
		File.WriteAllText(Path.Combine(destination, "stale.txt"), "stale");

		ExportJobStatus final = await runner.RunAsync(destination, (control, staging) =>
		{
			File.WriteAllText(Path.Combine(staging, "partial.txt"), "partial");
			throw new InvalidOperationException("Simulated failure");
		}).WaitAsync(Timeout);

		using (Assert.Multiple())
		{
			await Assert.That(final.State).IsEqualTo(ExportJobState.Failed);
			await Assert.That(final.Message).Contains("Simulated failure");
			await Assert.That(final.Message).Contains(destination);
			await Assert.That(File.Exists(Path.Combine(destination, "stale.txt"))).IsFalse().Because("a direct export had already deleted the old content");
			await Assert.That(File.ReadAllText(Path.Combine(destination, "partial.txt"))).IsEqualTo("partial");
			await Assert.That(temp.ListEntries()).IsEqualTo("Export");
		}
	}

	[Test]
	public async Task ContentAddedToTheDestinationDuringTheExportIsNotReplaced()
	{
		ExportJobRunner runner = new();
		using TempFolder temp = new(nameof(ContentAddedToTheDestinationDuringTheExportIsNotReplaced));
		string destination = Path.Combine(temp.FullName, "Export");
		string? stagingPath = null;

		ExportJobStatus final = await runner.RunAsync(destination, (control, staging) =>
		{
			stagingPath = staging;
			File.WriteAllText(Path.Combine(staging, "export.txt"), "export");
			Directory.CreateDirectory(destination);
			File.WriteAllText(Path.Combine(destination, "external.txt"), "external");
		}).WaitAsync(Timeout);

		using (Assert.Multiple())
		{
			await Assert.That(final.State).IsEqualTo(ExportJobState.Failed);
			await Assert.That(final.Message).Contains(stagingPath!);
			await Assert.That(File.ReadAllText(Path.Combine(destination, "external.txt"))).IsEqualTo("external");
			await Assert.That(File.Exists(Path.Combine(destination, "export.txt"))).IsFalse();
			await Assert.That(File.ReadAllText(Path.Combine(stagingPath!, "export.txt"))).IsEqualTo("export").Because("the finished export is kept");
		}
	}

	[Test]
	public async Task RootDestinationFailsBeforeExporting()
	{
		ExportJobRunner runner = new();
		string root = Path.GetPathRoot(Path.GetTempPath())!;
		bool exported = false;

		ExportJobStatus final = await runner.RunAsync(root, (control, staging) => exported = true).WaitAsync(Timeout);

		using (Assert.Multiple())
		{
			await Assert.That(final.State).IsEqualTo(ExportJobState.Failed);
			await Assert.That(final.Message).StartsWith("The export could not start");
			await Assert.That(exported).IsFalse();
			await Assert.That(runner.GetStatus()).IsEqualTo(final);
		}
	}

	[Test]
	public async Task ConcurrentStatusReadsAndRequestsAreConsistent()
	{
		ExportJobRunner runner = new();
		using TempFolder temp = new(nameof(ConcurrentStatusReadsAndRequestsAreConsistent));
		string destination = Path.Combine(temp.FullName, "Export");
		using ManualResetEventSlim started = new();
		using ManualResetEventSlim proceed = new();

		Task<ExportJobStatus> run = runner.RunAsync(destination, (control, staging) =>
		{
			started.Set();
			proceed.Wait(Timeout);
			control.Checkpoint();
		});
		await WaitUntil(() => started.IsSet);

		Task<List<ExportJobStatus>>[] readers = new Task<List<ExportJobStatus>>[8];
		for (int i = 0; i < readers.Length; i++)
		{
			int reader = i;
			readers[i] = Task.Run(() =>
			{
				List<ExportJobStatus> statuses = [];
				for (int j = 0; j < 500; j++)
				{
					statuses.Add(runner.GetStatus());
					if (j % 50 == 0)
					{
						statuses.Add(reader % 2 == 0 ? runner.Pause() : runner.Resume());
					}
				}
				return statuses;
			});
		}
		List<ExportJobStatus>[] results = await Task.WhenAll(readers).WaitAsync(Timeout);
		runner.Resume();
		proceed.Set();
		ExportJobStatus final = await run.WaitAsync(Timeout);

		List<ExportJobStatus> all = results.SelectMany(list => list).ToList();
		using (Assert.Multiple())
		{
			await Assert.That(all.Count).IsEqualTo(8 * 510);
			await Assert.That(all.All(status => status.Id == 1)).IsTrue();
			await Assert.That(all.All(status => status.State is ExportJobState.Running or ExportJobState.Pausing)).IsTrue()
				.Because("the export never reached a checkpoint while the requests ran");
			await Assert.That(final.State).IsEqualTo(ExportJobState.Succeeded);
		}
	}

	[Test]
	public async Task UnstagedJobSucceedsWithoutAStagingFolder()
	{
		ExportJobRunner runner = new();
		using TempFolder temp = new(nameof(UnstagedJobSucceedsWithoutAStagingFolder));
		string destination = Path.Combine(temp.FullName, "Game.unitypackage");

		ExportJobStatus final = await runner.RunUnstagedAsync(destination, control =>
		{
			File.WriteAllText(destination, "package");
			control.StepFinished(0, 1);
		}).WaitAsync(Timeout);

		using (Assert.Multiple())
		{
			await Assert.That(final.State).IsEqualTo(ExportJobState.Succeeded);
			await Assert.That(final.Destination).IsEqualTo(destination);
			await Assert.That(final.Current).IsEqualTo(1);
			await Assert.That(temp.ListEntries()).IsEqualTo("Game.unitypackage").Because("no staging folder is created");
		}
	}

	[Test]
	public async Task UnstagedJobCanBePausedAndResumed()
	{
		ExportJobRunner runner = new();
		using TempFolder temp = new(nameof(UnstagedJobCanBePausedAndResumed));
		string destination = Path.Combine(temp.FullName, "Game.unitypackage");
		using ManualResetEventSlim started = new();
		using ManualResetEventSlim proceed = new();
		bool secondStepRan = false;

		Task<ExportJobStatus> run = runner.RunUnstagedAsync(destination, control =>
		{
			started.Set();
			proceed.Wait(Timeout);
			control.StepFinished(0, 2);
			secondStepRan = true;
			control.StepFinished(1, 2);
		});

		await WaitUntil(() => started.IsSet);
		runner.Pause();
		proceed.Set();
		await WaitUntil(() => runner.GetStatus().State == ExportJobState.Paused);
		bool secondStepRanWhilePaused = secondStepRan;
		runner.Resume();
		ExportJobStatus final = await run.WaitAsync(Timeout);

		using (Assert.Multiple())
		{
			await Assert.That(secondStepRanWhilePaused).IsFalse();
			await Assert.That(final.State).IsEqualTo(ExportJobState.Succeeded);
			await Assert.That(final.Current).IsEqualTo(2);
		}
	}

	[Test]
	public async Task CancelledUnstagedJobReportsThatTheDestinationWasNotChanged()
	{
		ExportJobRunner runner = new();
		using TempFolder temp = new(nameof(CancelledUnstagedJobReportsThatTheDestinationWasNotChanged));
		string destination = Path.Combine(temp.FullName, "Game.unitypackage");
		using ManualResetEventSlim started = new();

		Task<ExportJobStatus> run = runner.RunUnstagedAsync(destination, control =>
		{
			started.Set();
			// The export keeps reaching checkpoints until the cancel request makes one throw.
			while (true)
			{
				control.Checkpoint();
				Thread.Sleep(5);
			}
		});

		await WaitUntil(() => started.IsSet);
		runner.Cancel();
		ExportJobStatus final = await run.WaitAsync(Timeout);

		using (Assert.Multiple())
		{
			await Assert.That(final.State).IsEqualTo(ExportJobState.Cancelled);
			await Assert.That(final.Message).Contains("was not changed");
			await Assert.That(runner.GetStatus().State).IsEqualTo(ExportJobState.Cancelled);
		}
	}

	[Test]
	public async Task FailedUnstagedJobReportsTheFailure()
	{
		ExportJobRunner runner = new();

		ExportJobStatus final = await runner.RunUnstagedAsync("Game.unitypackage", _ => throw new InvalidOperationException("packing broke")).WaitAsync(Timeout);

		using (Assert.Multiple())
		{
			await Assert.That(final.State).IsEqualTo(ExportJobState.Failed);
			await Assert.That(final.Message).Contains("packing broke");
		}
	}

	[Test]
	public async Task UnstagedJobIsRejectedWhileAnotherJobRuns()
	{
		ExportJobRunner runner = new();
		using TempFolder temp = new(nameof(UnstagedJobIsRejectedWhileAnotherJobRuns));
		using ManualResetEventSlim started = new();
		using ManualResetEventSlim proceed = new();
		bool secondRan = false;

		Task<ExportJobStatus> first = runner.RunAsync(Path.Combine(temp.FullName, "Export"), (_, _) =>
		{
			started.Set();
			proceed.Wait(Timeout);
		});
		await WaitUntil(() => started.IsSet);
		ExportJobStatus second = await runner.RunUnstagedAsync(Path.Combine(temp.FullName, "Game.unitypackage"), _ => secondRan = true).WaitAsync(Timeout);
		proceed.Set();
		ExportJobStatus firstFinal = await first.WaitAsync(Timeout);

		using (Assert.Multiple())
		{
			await Assert.That(second.State).IsEqualTo(ExportJobState.Rejected);
			await Assert.That(secondRan).IsFalse();
			await Assert.That(firstFinal.State).IsEqualTo(ExportJobState.Succeeded);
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
