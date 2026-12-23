using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;

/// <summary>
/// A direct call to an address with managed owners.
/// </summary>
/// <param name="Caller">The method that contains the call.</param>
/// <param name="Origin">The address of the call instruction.</param>
/// <param name="Target">The address that is called.</param>
/// <param name="Arguments">What the caller passes.</param>
internal sealed record CallSite(ManagedMethod Caller, long Origin, ulong Target, ICallArguments Arguments)
{
	/// <summary>
	/// The objects on which no constructor has been called so far: the ones that the caller has just allocated, and <c>this</c> in a
	/// constructor.
	/// </summary>
	public ImmutableArray<Term> Unconstructed { get; init; } = [];

	/// <summary>
	/// The addresses of the methods whose code the called function repeats, if it is no method itself.
	/// </summary>
	public ImmutableArray<ulong> Originals { get; init; } = [];

	/// <summary>
	/// Compares what the caller has on the stack with a type, or null if it cannot.
	/// </summary>
	public FitPlace? FitPlace { get; init; }

	/// <summary>
	/// The classes whose static constructor has certainly run before the call.
	/// </summary>
	public IReadOnlySet<ManagedType> Initialized { get; init; } = ImmutableHashSet<ManagedType>.Empty;

	/// <summary>
	/// The class that the caller initializes right before the call, or null.
	/// </summary>
	public ManagedType? LastInitialized { get; init; }

	/// <summary>
	/// What the caller does with the result, as far as that is certain, or null if nothing is known.
	/// </summary>
	public ResultUse? Use { get; init; }

	/// <summary>
	/// The type of the value in the object on which the method is called, or null if the object is something else.
	/// </summary>
	public ManagedType? Boxed { get; init; }
}
