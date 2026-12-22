using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// Reads the machine code of a method and refuses methods with exception handlers.
/// </summary>
/// <remarks>
/// Produced by the native part from the image, the unwind table and the limits. Consumed by <see cref="NativeBodyEngine"/> before
/// anything else, so nothing behind it ever sees a method with a handler.
/// </remarks>
internal interface IMethodCodeReader
{
	/// <summary>
	/// The code at the entry of a method.
	/// </summary>
	/// <exception cref="StubException">
	/// The method has a handler (<see cref="StubReason.ExceptionHandler"/>), a handler cannot be ruled out
	/// (<see cref="StubReason.UnknownUnwindInformation"/>), it is too large (<see cref="StubReason.CodeSizeLimit"/>), or its bytes
	/// are not in the image (<see cref="StubReason.NoNativeCode"/>).
	/// </exception>
	MethodCode Read(ulong address);
}
