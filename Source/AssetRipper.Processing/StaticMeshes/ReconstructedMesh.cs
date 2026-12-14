using AssetRipper.SourceGenerated.Extensions;

namespace AssetRipper.Processing.StaticMeshes;

/// <summary>
/// The local space mesh of one static batched renderer, recovered from its combined mesh.
/// </summary>
/// <param name="Data">The recovered mesh data.</param>
/// <param name="PositionTolerance">
/// An upper bound for the rounding error of the recovered positions.
/// Combined meshes are stored in world space with single precision, so distant or small objects are less precise.
/// </param>
/// <param name="DirectionErrorAmplification">
/// How much undoing the transformation can amplify the rounding error of the stored normals and tangents.
/// This is 1 for rotations and uniform scales, and grows with non-uniform scaling.
/// </param>
/// <param name="LightmapUVScale">
/// How much the error of the lightmap UVs was amplified by removing the lightmap scale and offset. This is 1 when nothing was removed.
/// </param>
/// <param name="UV1WasCopyOfUV0">
/// Whether UV1 was removed because it only repeated UV0. The original mesh had no UV1, or one equal to UV0.
/// </param>
/// <param name="UV2WasReplaced">
/// Whether UV2 was removed because static batching replaced it with realtime lightmap UVs. The original UV2 is unknown.
/// </param>
internal sealed record class ReconstructedMesh(
	MeshData Data,
	double PositionTolerance,
	double DirectionErrorAmplification,
	double LightmapUVScale,
	bool UV1WasCopyOfUV0,
	bool UV2WasReplaced);
