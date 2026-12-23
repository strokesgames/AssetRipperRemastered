using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// Thrown if a method calls a function of which nothing is known, neither from the metadata nor from the runtime.
/// </summary>
internal sealed class UnknownFunctionException : StubException
{
	/// <summary>
	/// The address of the function.
	/// </summary>
	public ulong Address { get; }

	public UnknownFunctionException(ulong address)
		: base(StubReason.UnknownNativeFunction, $"0x{address:x}")
	{
		Address = address;
	}
}
