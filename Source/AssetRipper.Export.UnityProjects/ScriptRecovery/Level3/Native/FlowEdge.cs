using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// A way from the end of one block to a place in the code, with everything that is known there.
/// </summary>
/// <param name="Target">The address where the method goes on.</param>
/// <param name="State">The registers and the stack.</param>
/// <param name="NonNull">The references that are not null.</param>
/// <param name="Conditions">Conditions that hold, as far as they can be of use.</param>
/// <param name="InitializedClasses">The classes whose static constructor has run.</param>
/// <param name="LoadedSlots">The metadata slots that hold their handles.</param>
/// <param name="IsEverythingLoaded">Whether all slots of the method do.</param>
internal sealed record FlowEdge(ulong Target, NativeState State, IReadOnlySet<Term> NonNull, IReadOnlySet<Term> Conditions, IReadOnlySet<ManagedType> InitializedClasses, IReadOnlySet<ulong> LoadedSlots, bool IsEverythingLoaded);
