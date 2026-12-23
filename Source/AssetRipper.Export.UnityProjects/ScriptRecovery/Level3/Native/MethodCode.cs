using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// The machine code of one method.
/// </summary>
/// <remarks>
/// Produced by <see cref="IMethodCodeReader"/> and consumed by <see cref="IMethodLifter"/>. It exists only for a method of which it is known
/// where its exceptions go, provided that a method that is not exact turns out to be a leaf function, which cannot have a handler.
/// </remarks>
internal sealed class MethodCode
{
	/// <summary>
	/// The address of the first instruction.
	/// </summary>
	public ulong Address { get; }

	/// <summary>
	/// The parts of the method. The first one starts at <see cref="Address"/>.
	/// </summary>
	public ImmutableArray<CodeRange> Ranges { get; }

	/// <summary>
	/// The bytes of each part.
	/// </summary>
	public ImmutableArray<ImmutableArray<byte>> Bytes { get; }

	/// <summary>
	/// Whether the ranges are exactly the method. If not, there is no unwind information, the first range only says how far the
	/// method can reach, and the lifter finds its end by following the code. It has to be the code of a leaf function: see
	/// <see cref="LeafFunctions"/>.
	/// </summary>
	public bool IsExact { get; }

	/// <summary>
	/// The processor that the code is for.
	/// </summary>
	public NativeProcessor Processor { get; }

	/// <summary>
	/// Where the exceptions go that are thrown in the method, or null if all of them leave it.
	/// </summary>
	public FunctionHandlers? Handlers { get; init; }

	public MethodCode(ulong address, ImmutableArray<CodeRange> ranges, ImmutableArray<ImmutableArray<byte>> bytes, bool isExact, NativeProcessor processor = NativeProcessor.X64)
	{
		Processor = processor;
		Address = address;
		Ranges = ranges;
		Bytes = bytes;
		IsExact = isExact;
	}
}
