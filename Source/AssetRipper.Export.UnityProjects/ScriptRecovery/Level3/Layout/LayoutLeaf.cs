using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;

/// <summary>
/// A single value at a fixed offset inside an object, a structure or the static fields of a class.
/// </summary>
/// <param name="Path">
/// The fields that lead to the value, from the outside to the inside. It has more than one if the value is in nested structures, and
/// none if the type itself is a single value.
/// </param>
/// <param name="Offset">The offset in bytes. For an object it counts from the start of the object, header included.</param>
/// <param name="Type">The type of the value, which is never a structure.</param>
internal sealed record LayoutLeaf(ImmutableArray<ManagedField> Path, int Offset, ManagedType Type)
{
	/// <summary>
	/// The number of bytes of the value.
	/// </summary>
	public int Size => Type.Width / 8;
}
