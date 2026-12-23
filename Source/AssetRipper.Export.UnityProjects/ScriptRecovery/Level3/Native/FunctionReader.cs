using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native.Arm64;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using System.Collections.Immutable;
using System.Runtime.InteropServices;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// Reads the code of functions, as far as the unwind information says what belongs to them.
/// </summary>
internal sealed class FunctionReader
{
	/// <summary>
	/// The distance between two places where the compiler can start a function.
	/// </summary>
	private const uint FunctionAlignment = 16;

	private readonly INativeImage image;
	private readonly IUnwindTable unwindTable;
	private readonly EngineLimits limits;

	public FunctionReader(INativeImage image, IUnwindTable unwindTable, EngineLimits limits)
	{
		this.image = image;
		this.unwindTable = unwindTable;
		this.limits = limits;
	}

	/// <summary>
	/// Reads the function that starts at an address.
	/// </summary>
	/// <param name="address">The address.</param>
	/// <param name="code">The code, or null if it cannot be read.</param>
	/// <param name="hasHandler">
	/// Whether the function has an exception handler, which is code that nothing in the function jumps to and that is not in the result.
	/// </param>
	/// <returns>
	/// Null if the code was read. Otherwise the reason: it is not known whether there is a handler
	/// (<see cref="StubReason.UnknownUnwindInformation"/>), the function is too large (<see cref="StubReason.CodeSizeLimit"/>), or its
	/// bytes are not in the image (<see cref="StubReason.NoNativeCode"/>).
	/// </returns>
	public StubReason? Read(ulong address, out MethodCode? code, out bool hasHandler)
	{
		code = null;
		hasHandler = false;
		if (!image.IsExecutable(address))
		{
			return StubReason.NoNativeCode;
		}
		switch (unwindTable.Find(address, out UnwindEntry? entry))
		{
			case UnwindLookup.Found:
				hasHandler = entry!.HasHandler;
				return ReadFunction(address, entry, out code);
			case UnwindLookup.Missing when image.Platform is NativePlatform.Windows:
				return ReadLeafFunction(address, out code);
			default:
				return StubReason.UnknownUnwindInformation;
		}
	}

	private StubReason? ReadFunction(ulong address, UnwindEntry entry, out MethodCode? code)
	{
		code = null;
		if (entry.Ranges[0].Start != address)
		{
			// The information belongs to something else that happens to contain the address.
			return StubReason.UnknownUnwindInformation;
		}
		if (entry.Ranges.Sum(r => (long)r.Length) > limits.CodeBytes)
		{
			return StubReason.CodeSizeLimit;
		}
		ImmutableArray<ImmutableArray<byte>>.Builder parts = ImmutableArray.CreateBuilder<ImmutableArray<byte>>();
		foreach (CodeRange range in entry.Ranges)
		{
			byte[] bytes = new byte[range.Length];
			if (!image.TryRead(range.Start, bytes))
			{
				return StubReason.NoNativeCode;
			}
			parts.Add(ImmutableCollectionsMarshal.AsImmutableArray(bytes));
		}
		ImmutableArray<CodeRange> ranges = entry.Ranges;
		if (image.Platform.GetProcessor() is NativeProcessor.Arm64)
		{
			foreach (CodeRange patch in Arm64LinkerPatches.Find(image, address, parts[0].AsSpan()))
			{
				byte[] bytes = new byte[patch.Length];
				if (image.TryRead(patch.Start, bytes))
				{
					ranges = ranges.Add(patch);
					parts.Add(ImmutableCollectionsMarshal.AsImmutableArray(bytes));
				}
			}
		}
		code = new MethodCode(address, ranges, parts.ToImmutable(), true, image.Platform.GetProcessor());
		return null;
	}

	/// <summary>
	/// Reads a function without unwind information, which on Windows neither uses the stack nor calls anything.
	/// </summary>
	/// <remarks>
	/// Nothing says where it ends, so everything up to the next function that does have information is read. It does not matter if
	/// that is a little too much, because the lifter only follows the code from the entry. Whoever follows it has to check with
	/// <see cref="LeafFunctions"/> that the code really does without the information, which may also be damaged.
	/// </remarks>
	private StubReason? ReadLeafFunction(ulong address, out MethodCode? code)
	{
		code = null;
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
			return StubReason.NoNativeCode;
		}
		code = new MethodCode(address, [new CodeRange(address, (uint)bytes.Count)], [[.. bytes]], false);
		return null;
	}
}
