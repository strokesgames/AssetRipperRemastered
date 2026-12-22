using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;

/// <summary>
/// What is known about a method from lifting its own machine code.
/// </summary>
/// <remarks>
/// <para>
/// Produced by the calls part with the lifter. Consumed by the planner and, independently, by the checker.
/// </para>
/// <para>
/// A summary is computed on demand and kept. It depends only on the method, never on who asks or when. Methods that call each other
/// in a circle are not empty, whichever of them is asked about first.
/// </para>
/// </remarks>
internal interface ICalleeSummaries
{
	/// <summary>
	/// Whether calling a method certainly does nothing at all: it has no effects and calls only methods that have none.
	/// </summary>
	/// <remarks>
	/// It is true for a constructor whose whole chain of base constructors is empty. False also means "not known". The method must
	/// have native code of its own; what its name or metadata suggest does not count.
	/// </remarks>
	bool IsEmpty(ManagedMethod method);

	/// <summary>
	/// Everything that calling a method does, or null if that is not known or too much to look for it in other methods.
	/// </summary>
	/// <remarks>
	/// A native compiler can put this code into the callers of the method.
	/// </remarks>
	CalleeMeaning? FindMeaning(ManagedMethod method);
}
