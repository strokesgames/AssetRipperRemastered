using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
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

	/// <summary>
	/// How often shared code reads a pointer from a table that it finds through the first pointer in its own <c>MethodInfo</c>.
	/// </summary>
	public FrozenDictionary<ClassContextAccess, int> ClassContexts { get; }

	/// <summary>
	/// The offsets in its own <c>MethodInfo</c> at which shared code finds the address of a table of pointers.
	/// </summary>
	public FrozenDictionary<int, int> MethodContexts { get; }

	/// <summary>
	/// The offsets in a structure from a runtime generic context at which shared code finds the address of a function that it calls with
	/// this structure. Only a <c>MethodInfo</c> is used like that.
	/// </summary>
	public FrozenDictionary<int, int> MethodPointers { get; }

	/// <summary>
	/// The offsets in a <c>MethodInfo</c> at which code finds the address of a function for a delegate or for a generic method that can be
	/// overridden. The constructor of a delegate copies it from the method of a metadata slot into the new object. For a generic method,
	/// a function of the runtime gets the method of a slot and returns another one, which the call uses.
	/// </summary>
	public FrozenDictionary<int, int> VirtualMethodPointers { get; }

	private GeneratedCodeCensus(GeneratedCodeCounts counts)
	{
		Calls = counts.Calls.ToFrozenDictionary();
		StaticAccesses = counts.StaticAccesses.ToFrozenDictionary();
		VirtualEntries = counts.VirtualEntries.ToFrozenDictionary();
		VirtualMethodDistances = counts.VirtualMethodDistances.ToFrozenDictionary();
		ClassContexts = counts.ClassContexts.ToFrozenDictionary();
		MethodContexts = counts.MethodContexts.ToFrozenDictionary();
		MethodPointers = counts.MethodPointers.ToFrozenDictionary();
		VirtualMethodPointers = counts.VirtualMethodPointers.ToFrozenDictionary();
	}

	/// <summary>
	/// Reads all generated code.
	/// </summary>
	/// <param name="image">The image.</param>
	/// <param name="usages">The metadata slots.</param>
	/// <param name="starts">The addresses at which methods start, sorted.</param>
	/// <param name="findMethodInfo">The register in which shared code gets its own <c>MethodInfo</c>, or null for other code.</param>
	public static GeneratedCodeCensus Take(INativeImage image, IMetadataUsages usages, ImmutableArray<ulong> starts, Func<ulong, NativeRegister?> findMethodInfo)
	{
		FrozenSet<ulong> managed = starts.ToFrozenSet();
		GeneratedCodeCounts total = new();
		Lock merging = new();
		Parallel.For(0, starts.Length, () => CreateScanner(image, usages, managed), (index, _, scanner) =>
		{
			ulong end = index + 1 < starts.Length ? starts[index + 1] : ulong.MaxValue;
			scanner.Scan(starts[index], (int)ulong.Min(end - starts[index], MaximumCodeLength), findMethodInfo(starts[index]));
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

	private static IGeneratedCodeScanner CreateScanner(INativeImage image, IMetadataUsages usages, FrozenSet<ulong> managed)
	{
		return image.Platform.GetProcessor() is NativeProcessor.Arm64 ? new Arm64GeneratedCodeScanner(image, usages, managed) : new GeneratedCodeScanner(image, usages, managed);
	}
}
