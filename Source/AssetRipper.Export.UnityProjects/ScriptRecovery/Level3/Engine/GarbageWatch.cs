namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

/// <summary>
/// Asks the garbage collector to look at the whole memory now and then while the methods of a game are recovered.
/// </summary>
/// <remarks>
/// Most of what belongs to a method dies with it. But a method can take longer than the time between two collections, and then what is
/// left of it counts as old. The collector lets old garbage lie until there is as much of it as there is living memory, and that is more
/// than a gigabyte in a large game. The question costs a second or two of one thread, so it is only asked if there is enough to gain.
/// Nothing about the bodies depends on it.
/// </remarks>
internal sealed class GarbageWatch
{
	/// <summary>
	/// How much the memory may grow before somebody looks for garbage.
	/// </summary>
	private const long MaximumGrowth = 512L << 20;

	/// <summary>
	/// The number of methods between two looks at the size of the memory.
	/// </summary>
	private const int Interval = 64;

	private int methodCount;
	private int isLooking;

	/// <summary>
	/// The number of the last complete collection when the next one was asked for. It runs next to the methods and takes a while.
	/// </summary>
	private long askedAfter = -1;

	/// <summary>
	/// Notes that a method is finished.
	/// </summary>
	public void MethodFinished()
	{
		if (Interlocked.Increment(ref methodCount) % Interval != 0 || Interlocked.Exchange(ref isLooking, 1) != 0)
		{
			return;
		}
		GCMemoryInfo background = GC.GetGCMemoryInfo(GCKind.Background);
		GCMemoryInfo blocking = GC.GetGCMemoryInfo(GCKind.FullBlocking);
		GCMemoryInfo last = background.Index > blocking.Index ? background : blocking;
		if (last.Index != askedAfter && GC.GetTotalMemory(false) > last.HeapSizeBytes - last.FragmentedBytes + MaximumGrowth)
		{
			askedAfter = last.Index;
			GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, false);
		}
		Volatile.Write(ref isLooking, 0);
	}
}
