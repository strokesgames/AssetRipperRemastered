namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Execution;

/// <summary>
/// Runs what a method leaves for later, such as the code behind <c>await Task.Yield()</c>.
/// </summary>
/// <remarks>
/// Otherwise the thread pool runs it at any time, and two runs of the same method are different. In Unity the main thread does it, too.
/// </remarks>
internal sealed class LaterWork : SynchronizationContext
{
	/// <summary>
	/// Some methods always leave something for later.
	/// </summary>
	private const int MaximumSteps = 50;

	private readonly Queue<(SendOrPostCallback Callback, object? State)> steps = new();

	/// <inheritdoc/>
	public override void Post(SendOrPostCallback d, object? state)
	{
		// A step can end on another thread, which must not disturb the queue.
		lock (steps)
		{
			steps.Enqueue((d, state));
		}
	}

	/// <inheritdoc/>
	public override SynchronizationContext CreateCopy()
	{
		return this;
	}

	/// <summary>
	/// Runs a method and then, in their order, the steps that it leaves for later.
	/// </summary>
	/// <returns>The result of the method.</returns>
	public static object? Run(Func<object?> method)
	{
		SynchronizationContext? previous = Current;
		LaterWork work = new();
		SetSynchronizationContext(work);
		try
		{
			object? result = method.Invoke();
			for (int i = 0; i < MaximumSteps && work.TryTake(out (SendOrPostCallback Callback, object? State) step); i++)
			{
				step.Callback.Invoke(step.State);
			}
			return result;
		}
		finally
		{
			SetSynchronizationContext(previous);
		}
	}

	private bool TryTake(out (SendOrPostCallback Callback, object? State) step)
	{
		lock (steps)
		{
			return steps.TryDequeue(out step);
		}
	}
}
