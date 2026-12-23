using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

/// <summary>
/// The global variables through which generated code reaches types, methods, fields and strings.
/// </summary>
/// <remarks>
/// <para>
/// Produced by the runtime part from the metadata usages that Cpp2IL reads. Consumed by the lifter, which replaces a load from a slot
/// by the handle in it.
/// </para>
/// <para>
/// The lifter may only do so where the usage is certainly loaded: behind the initialization guard of the method, or in a version
/// that loads all usages at startup. A slot read before that is not a handle yet.
/// </para>
/// </remarks>
internal interface IMetadataSlots
{
	/// <summary>
	/// The content of the slot at an address, or null if there is no slot.
	/// </summary>
	/// <exception cref="StubException">
	/// There is a slot, but what it refers to does not resolve: <see cref="StubReason.UnresolvedMetadata"/>, or
	/// <see cref="StubReason.GenericCode"/> for a generic usage that is not supported.
	/// </exception>
	MetadataSlot? Find(ulong address);

	/// <inheritdoc cref="IMetadataUsages.FindList"/>
	ImmutableArray<ulong>? FindList(uint number);
}
