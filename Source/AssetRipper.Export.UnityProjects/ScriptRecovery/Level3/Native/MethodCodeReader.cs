using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// Reads the code of methods together with their exception handlers.
/// </summary>
/// <remarks>
/// A handler is code that nothing in the method jumps to, so whoever follows the code from its entry never sees it. The unwind
/// information is the only witness, and without it the method is refused. So is a method whose handlers are not understood.
/// </remarks>
internal sealed class MethodCodeReader : IMethodCodeReader
{
	private readonly FunctionReader functions;
	private readonly IUnwindTable unwindTable;
	private readonly IHandlerTable handlerTable;
	private readonly X86InternalCall? internalCall;

	/// <param name="image">The image.</param>
	/// <param name="unwindTable">Where the functions of the image start and end.</param>
	/// <param name="limits">What the engine may read at most.</param>
	/// <param name="internalCall">A function of the runtime that can be in the code of its callers, or null if there is none.</param>
	public MethodCodeReader(INativeImage image, IUnwindTable unwindTable, EngineLimits limits, X86InternalCall? internalCall = null)
	{
		this.internalCall = internalCall;
		functions = new FunctionReader(image, unwindTable, limits);
		this.unwindTable = unwindTable;
		handlerTable = HandlerTables.Create(image, unwindTable);
	}

	public MethodCode Read(ulong address)
	{
		StubReason? reason = functions.Read(address, out MethodCode? code, out bool hasHandler);
		if (code is null)
		{
			throw new StubException(hasHandler ? StubReason.ExceptionHandler : reason!.Value);
		}
		if (!hasHandler)
		{
			return code;
		}
		ImmutableArray<InternalCallCopy> copies = internalCall?.Find(code) ?? [];
		if (unwindTable.Find(address, out UnwindEntry? entry) is not UnwindLookup.Found || handlerTable.Read(entry!, copies) is not { } handlers)
		{
			throw new StubException(StubReason.ExceptionHandler, "unknown form");
		}
		return copies.IsEmpty
			? new MethodCode(code.Address, code.Ranges, code.Bytes, code.IsExact, code.Processor) { Handlers = handlers }
			// The only handlers can have been those of the copies.
			: new MethodCode(code.Address, code.Ranges, X86InternalCall.Replace(code, copies), code.IsExact, code.Processor) { Handlers = handlers.IsEmpty ? null : handlers };
	}
}
