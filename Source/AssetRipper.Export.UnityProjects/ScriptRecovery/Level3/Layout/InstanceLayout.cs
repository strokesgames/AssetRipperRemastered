using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;

/// <summary>
/// Places the fields of an instance of a generic type.
/// </summary>
/// <remarks>
/// The binary has no table for these types. The runtime computes their layout when it needs them, and it has to get the same as the C++
/// compiler, which laid out the structures in the generated code. Both put the fields one behind the other in the order of their
/// declaration, each at the next offset that its size allows. The tables of ordinary types can be computed in the same way, which
/// is how these rules are tested.
/// </remarks>
internal static class InstanceLayout
{
	/// <summary>
	/// Adds the leaves of fields that follow each other.
	/// </summary>
	/// <param name="layout">The layout of the types of the fields.</param>
	/// <param name="leaves">The list to add to.</param>
	/// <param name="structures">The list of the extents of fields that are structures.</param>
	/// <param name="fields">The fields in their order. One that is not known is null.</param>
	/// <param name="start">The offset behind everything that comes before.</param>
	/// <returns>The offset behind the last field, or null if a field is not known. Those before it are in the list even then.</returns>
	public static int? Place(ITypeLayout layout, List<LayoutLeaf> leaves, List<(int Offset, int Size)> structures, IEnumerable<ManagedField?> fields, int start)
	{
		int end = start;
		foreach (ManagedField? field in fields)
		{
			if (field is null || layout.GetSize(field.Type) is not { } size || layout.GetLeaves(field.Type) is not { } inner)
			{
				return null;
			}
			int offset = Align(end, GetAlignment(inner));
			leaves.AddRange(inner.Select(l => new LayoutLeaf([field, .. l.Path], offset + l.Offset, l.Type)));
			if (field.Type.Kind is ManagedTypeKind.Struct)
			{
				structures.Add((offset, size));
			}
			end = offset + size;
		}
		return end;
	}

	/// <summary>
	/// The size of a structure with certain leaves. One without any still takes a byte.
	/// </summary>
	public static int GetSize(ImmutableArray<LayoutLeaf> leaves)
	{
		return leaves.IsEmpty ? 1 : Align(leaves.Max(l => l.Offset + l.Size), GetAlignment(leaves));
	}

	/// <summary>
	/// The next multiple of an alignment, or null for no offset.
	/// </summary>
	public static int? Align(int? offset, int alignment)
	{
		return offset is { } value ? Align(value, alignment) : null;
	}

	/// <summary>
	/// The alignment of a value is that of its largest leaf, because a leaf is a number or a pointer.
	/// </summary>
	private static int GetAlignment(ImmutableArray<LayoutLeaf> leaves)
	{
		return leaves.IsEmpty ? 1 : leaves.Max(l => l.Size);
	}

	private static int Align(int offset, int alignment)
	{
		return (offset + alignment - 1) / alignment * alignment;
	}
}
