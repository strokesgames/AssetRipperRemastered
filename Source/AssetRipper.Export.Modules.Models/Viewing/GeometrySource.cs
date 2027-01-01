using AssetRipper.SourceGenerated.Classes.ClassID_137;
using AssetRipper.SourceGenerated.Extensions;
using System.Numerics;

namespace AssetRipper.Export.Modules.Models.Viewing;

/// <summary>
/// Something that the browser gets as one mesh.
/// </summary>
/// <remarks>
/// Two equal sources are one mesh for the browser, which draws it once for each instance. The assets in a source compare by reference.
/// </remarks>
public abstract record class GeometrySource
{
	/// <summary>
	/// The name for messages.
	/// </summary>
	public abstract string Name { get; }

	/// <summary>
	/// The renderer with the bones when this is a character in its pose, or null.
	/// </summary>
	public virtual ISkinnedMeshRenderer? PosedRenderer => null;

	/// <summary>
	/// About how many bytes it has in Geometry.bin, without reading it.
	/// </summary>
	public abstract long EstimatedSize { get; }

	/// <summary>
	/// Its box, only for the order of loading, without reading it.
	/// </summary>
	public abstract (Vector3 Center, Vector3 Extent) EstimatedBounds { get; }

	/// <summary>
	/// Reads the vertices and triangles. Can throw. Called from several threads.
	/// </summary>
	/// <returns>False when there is nothing to read.</returns>
	public abstract bool TryRead(out MeshData data);
}
