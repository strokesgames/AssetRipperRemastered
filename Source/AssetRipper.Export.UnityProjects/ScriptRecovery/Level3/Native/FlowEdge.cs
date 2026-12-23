using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// A way from the end of one block to a place in the code, with everything that is known there.
/// </summary>
/// <param name="Target">The address where the method goes on.</param>
/// <param name="State">The registers and the stack.</param>
/// <param name="Memory">The memory there.</param>
/// <param name="NonNull">The references that are not null.</param>
/// <param name="Conditions">Conditions that hold, as far as they can be of use.</param>
/// <param name="Zeros">Values that are zero, see <see cref="KnownZeros"/>.</param>
/// <param name="InitializedClasses">The classes whose static constructor has run.</param>
/// <param name="LoadedSlots">The metadata slots that hold their handles.</param>
/// <param name="Variables">
/// The places of variables. In the state they are ordinary places with the values of the variables, for a block that does not know the variables.
/// </param>
internal sealed record FlowEdge(ulong Target, NativeState State, Term Memory, IReadOnlySet<Term> NonNull, IReadOnlySet<Term> Conditions, IReadOnlySet<Term> Zeros, IReadOnlySet<ManagedType> InitializedClasses, IReadOnlySet<ulong> LoadedSlots,
	ImmutableArray<StackVariable> Variables)
{
	/// <summary>
	/// The fields of the arguments that have got a reference, from the first one on, see <see cref="ManagedMemory.StoredFields"/>.
	/// </summary>
	public ImmutableArray<Term> StoredFields { get; init; } = [];
}
