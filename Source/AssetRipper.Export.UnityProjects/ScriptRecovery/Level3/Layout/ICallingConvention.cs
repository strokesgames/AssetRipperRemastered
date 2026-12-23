using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;

/// <summary>
/// The calling convention of the platform.
/// </summary>
/// <remarks>
/// Produced by the layout part, once for each platform. Consumed by the lifter, for the entry and the returns of the method and for
/// every call in it.
/// </remarks>
internal interface ICallingConvention
{
	/// <summary>
	/// The registers of the processor.
	/// </summary>
	RegisterFile Registers { get; }

	/// <summary>
	/// How a method takes its arguments and returns its value.
	/// </summary>
	/// <exception cref="StubException">
	/// The layout of a structure is not known (<see cref="StubReason.UnknownTypeLayout"/>), or the method uses the different
	/// convention of fully shared generic code (<see cref="StubReason.GenericCode"/>).
	/// </exception>
	MethodPlacement GetPlacement(ManagedMethod method);

	/// <summary>
	/// Whether a callee leaves a register as it was. All others hold undefined values after a call.
	/// </summary>
	bool IsPreserved(NativeRegister register);

	/// <summary>
	/// The number of bytes above the return address that a callee may overwrite even though it has no arguments there.
	/// </summary>
	int ShadowSpace { get; }
}
