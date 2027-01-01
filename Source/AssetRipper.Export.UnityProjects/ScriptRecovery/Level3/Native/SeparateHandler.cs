using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// A handler that is a function of its own, as on Windows. It gets the stack pointer of the method, and returns where the method goes on.
/// </summary>
/// <param name="CatchObject">
/// The offset from the stack pointer of the method at which the runtime of C++ puts the address of the exception wrapper.
/// </param>
/// <param name="FrameRegister">
/// The number of the register that the method uses instead of its stack pointer, and what the register is ahead of it, or null.
/// </param>
/// <param name="Continuations">The places where the method can go on.</param>
/// <param name="HasNumbers">
/// Whether the handler returns the number of a continuation. Otherwise it returns the address, and there can be others than the known
/// ones.
/// </param>
internal sealed record SeparateHandler(int CatchObject, (int Register, int Offset)? FrameRegister, ImmutableArray<ulong> Continuations, bool HasNumbers)
{
	/// <summary>
	/// What to add to an address that the handler returns, because the method goes on in a copy of its code, see <see cref="HandlerExits"/>.
	/// </summary>
	public ulong ExitDistance { get; init; }
}
