using AssetRipper.SourceGenerated.Classes.ClassID_137;
using AssetRipper.SourceGenerated.Classes.ClassID_43;
using AssetRipper.SourceGenerated.Enums;
using AssetRipper.SourceGenerated.Extensions;
using System.Numerics;

namespace AssetRipper.Export.Modules.Models.Viewing;

/// <summary>
/// A mesh whose triangles use different layers of a texture array. Behind its own submeshes it has one more for each layer of each submesh.
/// </summary>
/// <param name="Source">The mesh as it is drawn.</param>
/// <param name="Mesh">The mesh in the game, which has the numbers of the layers.</param>
/// <param name="Coordinate">The number of the texture coordinate with the layers, see <see cref="MeshLayers"/>.</param>
public sealed record class LayeredGeometry(GeometrySource Source, IMesh Mesh, int Coordinate) : GeometrySource
{
	/// <inheritdoc/>
	public override string Name => Source.Name;

	/// <inheritdoc/>
	public override ISkinnedMeshRenderer? PosedRenderer => Source.PosedRenderer;

	/// <inheritdoc/>
	public override long EstimatedSize => Source.EstimatedSize;

	/// <inheritdoc/>
	public override (Vector3 Center, Vector3 Extent) EstimatedBounds => Source.EstimatedBounds;

	/// <inheritdoc/>
	public override bool TryRead(out MeshData data)
	{
		if (!Source.TryRead(out data))
		{
			return false;
		}

		if (MeshLayers.ReadNumbers(Mesh, Coordinate) is not { } numbers)
		{
			return true;
		}
		List<uint> indices = [.. data.ProcessedIndexBuffer];
		List<SubMeshData> subMeshes = [.. data.SubMeshes];
		foreach (MeshLayerPart part in MeshLayers.Sort(data.SubMeshes, data.ProcessedIndexBuffer, numbers))
		{
			subMeshes.Add(new SubMeshData(0, indices.Count, 0, part.Indices.Count, part.Indices.Count / 3, data.Vertices.Length, MeshTopology.Triangles, data.SubMeshes[part.SubMesh].LocalBounds));
			indices.AddRange(part.Indices);
		}
		data = data with { ProcessedIndexBuffer = indices.ToArray(), SubMeshes = subMeshes.ToArray() };
		return true;
	}
}
