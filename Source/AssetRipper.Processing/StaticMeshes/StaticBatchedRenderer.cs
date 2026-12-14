using AssetRipper.SourceGenerated.Classes.ClassID_25;
using AssetRipper.SourceGenerated.Classes.ClassID_33;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using AssetRipper.SourceGenerated.Classes.ClassID_43;

namespace AssetRipper.Processing.StaticMeshes;

/// <summary>
/// A renderer whose mesh was merged into a combined mesh by static batching.
/// </summary>
/// <param name="Renderer">The renderer with static batch information.</param>
/// <param name="MeshFilter">The mesh filter on the same GameObject. It references <paramref name="CombinedMesh"/>.</param>
/// <param name="Transform">The transform on the same GameObject.</param>
/// <param name="CombinedMesh">The combined mesh containing the world space geometry.</param>
/// <param name="SubMeshIndices">The submeshes of <paramref name="CombinedMesh"/> that belong to this renderer, in material order.</param>
/// <param name="GroupName">The cleaned GameObject name, used for grouping and for naming new meshes.</param>
internal sealed record class StaticBatchedRenderer(
	IRenderer Renderer,
	IMeshFilter MeshFilter,
	ITransform Transform,
	IMesh CombinedMesh,
	int[] SubMeshIndices,
	string GroupName);
