using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// The memory as instructions see it.
/// </summary>
/// <remarks>
/// The meaning of an instruction does not depend on what an address stands for, so the semantics only know this interface. That also
/// lets them be tested without a game.
/// </remarks>
internal interface INativeMemory
{
	/// <summary>
	/// Reads a value.
	/// </summary>
	/// <param name="state">The state whose stack is used.</param>
	/// <param name="origin">The address of the instruction.</param>
	/// <param name="address">The address, with width 64.</param>
	/// <param name="width">The number of bits, a multiple of 8.</param>
	/// <exception cref="StubException">It is not known what the address stands for.</exception>
	Term Load(NativeState state, ulong origin, Term address, int width);

	/// <summary>
	/// Writes a value, whose width is a multiple of 8.
	/// </summary>
	/// <inheritdoc cref="Load"/>
	void Store(NativeState state, ulong origin, Term address, Term value);
}
