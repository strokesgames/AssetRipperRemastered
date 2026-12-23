using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;

/// <summary>
/// How the arguments and the return value of a method are passed.
/// </summary>
internal sealed class MethodPlacement
{
	/// <summary>
	/// The IL arguments, in the order of <see cref="ManagedMethod.ArgumentTypes"/>.
	/// </summary>
	public ImmutableArray<ArgumentPlacement> Arguments { get; }

	/// <summary>
	/// Where the caller passes the <c>MethodInfo*</c>, which comes after all other arguments. A caller may leave it out of date or
	/// zero if the callee does not use it.
	/// </summary>
	public NativeLocation MethodInfo { get; }

	/// <summary>
	/// The parts of a return value in registers. Empty if there is none or if <see cref="ReturnBuffer"/> is used.
	/// </summary>
	public ImmutableArray<PlacedPiece> ReturnPieces { get; }

	/// <summary>
	/// Where the caller passes the address of the memory for a large return value, or null.
	/// </summary>
	public NativeLocation? ReturnBuffer { get; }

	/// <summary>
	/// Whether the callee returns the address in <see cref="ReturnBuffer"/> like an ordinary result.
	/// </summary>
	public bool ReturnsBufferAddress { get; }

	/// <summary>
	/// Whether the caller extends integer arguments of 8 and 16 bits to 32 bits by their sign, as Clang relies on for System V.
	/// </summary>
	public bool AreNarrowArgumentsExtended { get; }

	public MethodPlacement(ImmutableArray<ArgumentPlacement> arguments, NativeLocation methodInfo, ImmutableArray<PlacedPiece> returnPieces, NativeLocation? returnBuffer, bool areNarrowArgumentsExtended, bool returnsBufferAddress = true)
	{
		Arguments = arguments;
		MethodInfo = methodInfo;
		ReturnPieces = returnPieces;
		ReturnBuffer = returnBuffer;
		AreNarrowArgumentsExtended = areNarrowArgumentsExtended;
		ReturnsBufferAddress = returnsBufferAddress;
	}
}
