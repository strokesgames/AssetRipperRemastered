namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

/// <summary>
/// The numbers of a <see cref="GeneratedCodeCensus"/> while they are being counted, for a part of the code.
/// </summary>
internal sealed class GeneratedCodeCounts
{
	/// <inheritdoc cref="GeneratedCodeCensus.Calls"/>
	public Dictionary<ulong, CallTargetUse> Calls { get; } = [];

	/// <inheritdoc cref="GeneratedCodeCensus.StaticAccesses"/>
	public Dictionary<StaticAccess, int> StaticAccesses { get; } = [];

	/// <inheritdoc cref="GeneratedCodeCensus.VirtualEntries"/>
	public Dictionary<int, int> VirtualEntries { get; } = [];

	/// <inheritdoc cref="GeneratedCodeCensus.VirtualMethodDistances"/>
	public Dictionary<int, int> VirtualMethodDistances { get; } = [];

	/// <inheritdoc cref="GeneratedCodeCensus.ClassContexts"/>
	public Dictionary<ClassContextAccess, int> ClassContexts { get; } = [];

	/// <inheritdoc cref="GeneratedCodeCensus.MethodContexts"/>
	public Dictionary<int, int> MethodContexts { get; } = [];

	/// <inheritdoc cref="GeneratedCodeCensus.MethodPointers"/>
	public Dictionary<int, int> MethodPointers { get; } = [];

	/// <inheritdoc cref="GeneratedCodeCensus.VirtualMethodPointers"/>
	public Dictionary<int, int> VirtualMethodPointers { get; } = [];

	/// <summary>
	/// The numbers of one native function, which are all zero at first.
	/// </summary>
	public CallTargetUse GetCall(ulong target)
	{
		if (!Calls.TryGetValue(target, out CallTargetUse? use))
		{
			use = new CallTargetUse();
			Calls.Add(target, use);
		}
		return use;
	}

	/// <summary>
	/// Adds one to a number.
	/// </summary>
	public static void Increase<T>(Dictionary<T, int> counts, T key) where T : notnull
	{
		counts[key] = counts.GetValueOrDefault(key) + 1;
	}

	/// <summary>
	/// Adds the numbers of another part of the code.
	/// </summary>
	public void Add(GeneratedCodeCounts other)
	{
		foreach ((ulong target, CallTargetUse use) in other.Calls)
		{
			GetCall(target).Add(use);
		}
		Add(StaticAccesses, other.StaticAccesses);
		Add(VirtualEntries, other.VirtualEntries);
		Add(VirtualMethodDistances, other.VirtualMethodDistances);
		Add(ClassContexts, other.ClassContexts);
		Add(MethodContexts, other.MethodContexts);
		Add(MethodPointers, other.MethodPointers);
		Add(VirtualMethodPointers, other.VirtualMethodPointers);
	}

	private static void Add<T>(Dictionary<T, int> counts, Dictionary<T, int> other) where T : notnull
	{
		foreach ((T key, int count) in other)
		{
			counts[key] = counts.GetValueOrDefault(key) + count;
		}
	}
}
