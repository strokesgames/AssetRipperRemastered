using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// Turns the machine code of a method into its meaning.
/// </summary>
/// <remarks>
/// <para>
/// Produced by the native part, which gets the image, the runtime and type layouts, the calling convention, the helpers, the metadata
/// slots and the callee resolver when it is created. Consumed by <see cref="NativeBodyEngine"/>.
/// </para>
/// <para>
/// The result must describe every instruction on every path from the entry, in order. What must hold beyond
/// <see cref="LiftedMethodValidator"/>:
/// </para>
/// <list type="bullet">
/// <item>Every store, call, throw and barrier is an effect. A barrier is left out only as part of a metadata guard.</item>
/// <item>A call to an address with managed owners goes through the callee resolver; any other call needs a proven helper.</item>
/// <item>Code after a call is left out only if the helper certainly does not return.</item>
/// <item>A return value is cut down to the width of the return type.</item>
/// <item>For ELF, an integer division needs a divisor that is certainly not zero, because Clang treats zero as impossible.</item>
/// <item>Offsets become fields only if the static type of the object is known, and only if they match the layout.</item>
/// </list>
/// </remarks>
internal interface IMethodLifter
{
	/// <summary>
	/// Lifts a method.
	/// </summary>
	/// <param name="method">The method.</param>
	/// <param name="code">Its machine code.</param>
	/// <param name="terms">A new factory for the terms of the method.</param>
	/// <exception cref="StubException">Something in the method is not understood or not enabled.</exception>
	LiftedMethod Lift(ManagedMethod method, MethodCode code, TermFactory terms);

	/// <summary>
	/// Lifts a method with a copy of its code for each exception that goes on behind a <c>finally</c> block that is there only once, see
	/// <see cref="HandlerExits"/>. The result means the same, but no value says any more whether there is an exception.
	/// </summary>
	/// <param name="method">The method.</param>
	/// <param name="code">Its machine code.</param>
	/// <param name="terms">A new factory for the terms of the method.</param>
	/// <returns>The method, or null if it has no such block.</returns>
	/// <exception cref="StubException">Something in the method is not understood or not enabled.</exception>
	LiftedMethod? TryLiftSeparated(ManagedMethod method, MethodCode code, TermFactory terms)
	{
		return null;
	}
}
