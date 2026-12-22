using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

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
	private readonly FunctionReader functions;

	public MethodCodeReader(INativeImage image, IUnwindTable unwindTable, EngineLimits limits)
	{
		functions = new FunctionReader(image, unwindTable, limits);
	}

	public MethodCode Read(ulong address)
	{
		StubReason? reason = functions.Read(address, out MethodCode? code, out bool hasHandler);
		if (hasHandler)
		{
			throw new StubException(StubReason.ExceptionHandler);
		}
		return code ?? throw new StubException(reason!.Value);
	}
}
