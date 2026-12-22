using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;

/// <summary>
/// Where the fields of managed types are in memory.
/// </summary>
/// <remarks>
/// <para>
/// Produced by the layout part. Offsets come from the binary's own field offset tables, and sizes from its type sizes, never from a
/// computed layout alone. Consumed by the lifter, which turns offsets into fields, by the calling convention and by the IL evaluator,
/// which splits a structure into its leaves.
/// </para>
/// <para>
/// Null means "not known" and always leads to a stub. A type whose fields overlap has no known leaves.
/// </para>
/// </remarks>
internal interface ITypeLayout
{
	/// <summary>
	/// The number of bytes that a value of a type takes, padding at the end included, or null. A reference takes 8.
	/// </summary>
	int? GetSize(ManagedType type);

	/// <summary>
	/// The leaves of a value of a type by offset, or null. A type that is a single value has one leaf with an empty path.
	/// </summary>
	/// <remarks>
	/// Their order is the order of the operands of an aggregate term, and their positions number its members.
	/// </remarks>
	ImmutableArray<LayoutLeaf>? GetLeaves(ManagedType type);

	/// <summary>
	/// The leaves of an object that a range of bytes touches, or null if part of the range is not known to be a field or padding.
	/// </summary>
	/// <remarks>
	/// The range may cover several leaves or only a part of one; the caller compares offsets. An access to a reference must match the
	/// leaf exactly.
	/// </remarks>
	/// <param name="type">The class of the object as far as it is known. The object may be of a derived class.</param>
	/// <param name="offset">The offset of the range from the start of the object.</param>
	/// <param name="size">The number of bytes of the range.</param>
	ImmutableArray<LayoutLeaf>? FindInstanceLeaves(ManagedType type, int offset, int size);

	/// <summary>
	/// The leaves of the static fields of a class that a range of bytes touches, or null if part of the range is not known.
	/// </summary>
	/// <remarks>
	/// Static fields of thread-local storage and constants are not part of it.
	/// </remarks>
	/// <param name="type">The class whose static storage it is. Static fields of base classes are elsewhere.</param>
	/// <param name="offset">The offset of the range from the start of the static storage.</param>
	/// <param name="size">The number of bytes of the range.</param>
	ImmutableArray<LayoutLeaf>? FindStaticLeaves(ManagedType type, int offset, int size);
}
