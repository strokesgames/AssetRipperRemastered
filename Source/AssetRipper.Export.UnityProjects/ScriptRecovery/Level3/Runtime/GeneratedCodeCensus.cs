using System.Collections.Frozen;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

/// <summary>
/// What generated code as a whole tells about the runtime.
/// </summary>
/// <remarks>
/// All numbers are sums over all methods, so they do not depend on the order in which the methods were read.
/// </remarks>
internal sealed class GeneratedCodeCensus
{
	/// <summary>
	/// The number of bytes of one method that are read. The rest of a longer one is not counted.
	/// </summary>
	private const int MaximumCodeLength = 0x10000;

	/// <summary>
	/// How each native function that is not a managed method is called.
	/// </summary>
	public FrozenDictionary<ulong, CallTargetUse> Calls { get; }

	/// <summary>
	/// How often each access to memory behind a class occurs.
	/// </summary>
	public FrozenDictionary<StaticAccess, int> StaticAccesses { get; }

	/// <summary>
	/// The offsets from an object's class at which code reads the function pointer of a virtual call.
	/// </summary>
	public FrozenDictionary<int, int> VirtualEntries { get; }

	/// <summary>
	/// How far behind the function pointer of a virtual call its other argument from the same table is.
	/// </summary>
	public FrozenDictionary<int, int> VirtualMethodDistances { get; }

	private GeneratedCodeCensus(GeneratedCodeCounts counts)
	{
		Calls = counts.Calls.ToFrozenDictionary();
		StaticAccesses = counts.StaticAccesses.ToFrozenDictionary();
		VirtualEntries = counts.VirtualEntries.ToFrozenDictionary();
		VirtualMethodDistances = counts.VirtualMethodDistances.ToFrozenDictionary();
	}

	/// <summary>
	/// Reads all generated code.
	/// </summary>
	/// <param name="image">The image.</param>
	/// <param name="usages">The metadata slots.</param>
	/// <param name="starts">The addresses at which methods start, sorted.</param>
	public static GeneratedCodeCensus Take(INativeImage image, IMetadataUsages usages, ImmutableArray<ulong> starts)
	{
		FrozenSet<ulong> managed = starts.ToFrozenSet();
		GeneratedCodeCounts total = new();
		Lock merging = new();
		Parallel.For(0, starts.Length, () => new GeneratedCodeScanner(image, usages, managed), (index, _, scanner) =>
		{
			ulong end = index + 1 < starts.Length ? starts[index + 1] : ulong.MaxValue;
			scanner.Scan(starts[index], (int)ulong.Min(end - starts[index], MaximumCodeLength));
			return scanner;
		}, scanner =>
		{
			lock (merging)
			{
				total.Add(scanner.Counts);
			}
		});
		return new GeneratedCodeCensus(total);
	}
}
