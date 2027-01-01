namespace AssetRipper.Export.Tests.SharedReading;

/// <summary>
/// Somebody else who uses the game in the middle of what a test does.
/// </summary>
/// <remarks>
/// A test starts this at the worst moment and goes on when it is over, or has to wait for a lock. So nothing depends on the speed of
/// the computer: without the lock, it is always over before the test goes on.
/// </remarks>
internal sealed class SecondThread
{
	private readonly Thread thread;
	private Exception? exception;

	private SecondThread(Action action)
	{
		thread = new Thread(() =>
		{
			try
			{
				action();
			}
			catch (Exception ex)
			{
				exception = ex;
			}
		});
		thread.IsBackground = true;
	}

	/// <summary>
	/// Runs an action until it is over, or cannot go on.
	/// </summary>
	public static SecondThread Interrupt(Action action)
	{
		SecondThread result = new(action);
		result.thread.Start();
		// Only a thread that waits for a lock stays in this state.
		int blocked = 0;
		while (blocked < 20 && !result.thread.Join(5))
		{
			blocked = result.thread.ThreadState.HasFlag(ThreadState.WaitSleepJoin) ? blocked + 1 : 0;
		}
		return result;
	}

	/// <summary>
	/// Whether the action is over.
	/// </summary>
	public bool IsOver => !thread.IsAlive;

	/// <summary>
	/// Waits for the end of the action.
	/// </summary>
	/// <returns>What it threw, or null.</returns>
	public Exception? Finish()
	{
		thread.Join();
		return exception;
	}
}
