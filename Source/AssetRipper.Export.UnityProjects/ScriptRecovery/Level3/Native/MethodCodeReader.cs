using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using System.Collections.Immutable;
using System.Runtime.InteropServices;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// Reads the code of methods that certainly have no exception handler.
/// </summary>
/// <remarks>
/// A handler is code that nothing in the method jumps to, so whoever follows the code from its entry never sees it. The unwind
/// information is the only witness, and without it the method is refused.
/// </remarks>
internal sealed class MethodCodeReader : IMethodCodeReader
{
	/// <summary>
	/// The distance between two places where the compiler can start a function.
	/// </summary>
	private const uint FunctionAlignment = 16;

	private readonly INativeImage image;
	private readonly IUnwindTable unwindTable;
	private readonly EngineLimits limits;

	public MethodCodeReader(INativeImage image, IUnwindTable unwindTable, EngineLimits limits)
	{
		this.image = image;
		this.unwindTable = unwindTable;
		this.limits = limits;
	}

	public MethodCode Read(ulong address)
	{
		if (!image.IsExecutable(address))
		{
			throw new StubException(StubReason.NoNativeCode);
		}
		switch (unwindTable.Find(address, out UnwindEntry? entry))
		{
			case UnwindLookup.Found:
				return ReadFunction(address, entry!);
			case UnwindLookup.Missing when image.Platform is NativePlatform.Windows:
				return ReadLeafFunction(address);
			default:
				throw new StubException(StubReason.UnknownUnwindInformation);
		}
	}

	private MethodCode ReadFunction(ulong address, UnwindEntry entry)
	{
		if (entry.HasHandler)
		{
			throw new StubException(StubReason.ExceptionHandler);
		}
		if (entry.Ranges[0].Start != address)
		{
			// The information belongs to something else that happens to contain the address.
			throw new StubException(StubReason.UnknownUnwindInformation, "not the start of a function");
		}
		if (entry.Ranges.Sum(r => (long)r.Length) > limits.CodeBytes)
		{
			throw new StubException(StubReason.CodeSizeLimit);
		}
		ImmutableArray<ImmutableArray<byte>>.Builder parts = ImmutableArray.CreateBuilder<ImmutableArray<byte>>();
		foreach (CodeRange range in entry.Ranges)
		{
			byte[] bytes = new byte[range.Length];
			if (!image.TryRead(range.Start, bytes))
			{
				throw new StubException(StubReason.NoNativeCode);
			}
			parts.Add(ImmutableCollectionsMarshal.AsImmutableArray(bytes));
		}
		return new MethodCode(address, entry.Ranges, parts.ToImmutable(), true);
	}

	/// <summary>
	/// Reads a function without unwind information, which on Windows neither uses the stack nor calls anything.
	/// </summary>
	/// <remarks>
	/// Nothing says where it ends, so everything up to the next function that does have information is read. It does not matter if
	/// that is a little too much, because the lifter only follows the code from the entry.
	/// </remarks>
	private MethodCode ReadLeafFunction(ulong address)
	{
		List<byte> bytes = [];
		Span<byte> chunk = stackalloc byte[(int)FunctionAlignment];
		ulong position = address;
		while (bytes.Count < limits.CodeBytes)
		{
			int length = (int)(FunctionAlignment - (uint)(position % FunctionAlignment));
			if (bytes.Count > 0 && (unwindTable.Find(position, out _) is not UnwindLookup.Missing || !image.IsExecutable(position)))
			{
				break;
			}
			if (!image.TryRead(position, chunk[..length]))
			{
				break;
			}
			bytes.AddRange(chunk[..length]);
			position += (ulong)length;
		}
		if (bytes.Count == 0)
		{
			throw new StubException(StubReason.NoNativeCode);
		}
		return new MethodCode(address, [new CodeRange(address, (uint)bytes.Count)], [[.. bytes]], false);
	}
}
