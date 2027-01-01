using AssetRipper.GUI.Web.ExportJobs;

namespace AssetRipper.GUI.Web.Tests.ExportJobs;

/// <summary>
/// Short actions that cannot run beside an export, because both use the same streams.
/// </summary>
internal class RunWhileIdleTests
{
	private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);

	[Test]
	public async Task NothingRunsBesideAnExport()
	{
		ExportJobRunner runner = new();
		int count = 0;
		using ManualResetEventSlim started = new();
		using ManualResetEventSlim proceed = new();

		bool before = runner.TryRunWhileIdle(() => count++);
		Task<ExportJobStatus> export = runner.RunUnstagedAsync("Export", _ =>
		{
			started.Set();
			proceed.Wait(Timeout);
		});
		bool atStart = runner.TryRunWhileIdle(() => count++);
		started.Wait(Timeout);
		bool during = runner.TryRunWhileIdle(() => count++);
		proceed.Set();
		await export.WaitAsync(Timeout);
		bool after = runner.TryRunWhileIdle(() => count++);

		using (Assert.Multiple())
		{
			await Assert.That((before, atStart, during, after)).IsEqualTo((true, false, false, true));
			await Assert.That(count).IsEqualTo(2);
		}
	}

	/// <summary>
	/// The second action waits for the first one, because both could write the same assembly.
	/// </summary>
	[Test]
	public async Task OnlyOneActionRunsAtATime()
	{
		ExportJobRunner runner = new();
		bool isOverTooEarly = false;
		Thread? second = null;

		runner.TryRunWhileIdle(() =>
		{
			second = new Thread(() => runner.TryRunWhileIdle(static () => { }));
			second.IsBackground = true;
			second.Start();
			WaitUntilDoneOrBlocked(second);
			isOverTooEarly = !second.IsAlive;
		});
		second!.Join();

		await Assert.That(isOverTooEarly).IsFalse();
	}

	[Test]
	public async Task AnExportWaitsForTheAction()
	{
		ExportJobRunner runner = new();
		Task<ExportJobStatus>? export = null;
		Thread thread = new(() => export = runner.RunUnstagedAsync("Export", _ => { }));
		thread.IsBackground = true;
		int idAfterTheStart = -1;

		bool ran = runner.TryRunWhileIdle(() =>
		{
			thread.Start();
			WaitUntilDoneOrBlocked(thread);
			idAfterTheStart = runner.GetStatus().Id;
		});
		thread.Join();
		ExportJobStatus final = await export!.WaitAsync(Timeout);

		using (Assert.Multiple())
		{
			await Assert.That(ran).IsTrue();
			await Assert.That(idAfterTheStart).IsEqualTo(0).Because("the export has number 1 and could not start yet");
			await Assert.That(final.Id).IsEqualTo(1);
			await Assert.That(final.State).IsEqualTo(ExportJobState.Succeeded);
		}
	}

	/// <summary>
	/// Preparing the scripts of a large game takes seconds, and every request of the scene viewer asks for the status first.
	/// </summary>
	[Test]
	public async Task TheStatusDoesNotWaitForTheAction()
	{
		ExportJobRunner runner = new();
		bool isOver = false;

		runner.TryRunWhileIdle(() =>
		{
			Thread thread = new(() => runner.GetStatus());
			thread.IsBackground = true;
			thread.Start();
			WaitUntilDoneOrBlocked(thread);
			isOver = !thread.IsAlive;
		});

		await Assert.That(isOver).IsTrue();
	}

	[Test]
	public async Task AnActionThatFailsDoesNotBlockTheNextExport()
	{
		ExportJobRunner runner = new();

		await Assert.That(() => runner.TryRunWhileIdle(static () => throw new InvalidOperationException("Simulated failure."))).Throws<InvalidOperationException>();
		ExportJobStatus final = await Task.Run(() => runner.RunUnstagedAsync("Export", _ => { })).WaitAsync(Timeout);

		await Assert.That(final.State).IsEqualTo(ExportJobState.Succeeded);
	}

	private static void WaitUntilDoneOrBlocked(Thread thread)
	{
		// Only a thread that waits for a lock stays in this state.
		int blocked = 0;
		while (blocked < 20 && !thread.Join(5))
		{
			blocked = thread.ThreadState.HasFlag(ThreadState.WaitSleepJoin) ? blocked + 1 : 0;
		}
	}
}
