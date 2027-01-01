using AssetRipper.SourceGenerated.Classes.ClassID_1120;
using AssetRipper.SourceGenerated.Classes.ClassID_23;
using AssetRipper.SourceGenerated.Classes.ClassID_25;
using AssetRipper.SourceGenerated.Classes.ClassID_33;
using AssetRipper.SourceGenerated.Classes.ClassID_43;
using AssetRipper.SourceGenerated.Extensions;

namespace AssetRipper.Processing;

/// <summary>
/// Finds the mesh that a <see cref="ILightingDataAsset"/> stores for a renderer.
/// </summary>
internal static class RealtimeLightmapMesh
{
	/// <summary>
	/// Gets the mesh with the realtime lightmap UVs of the renderer.
	/// </summary>
	/// <remarks>
	/// Unity gives this mesh to the renderer as an additional vertex stream, and players of Unity 2020.1 and newer say which one it was.
	/// Without realtime global illumination there is none. Older players do not say it, so the mesh of the renderer is the best guess.
	/// </remarks>
	public static IMesh? Find(IRenderer renderer)
	{
		return renderer is IMeshRenderer meshRenderer && meshRenderer.Has_EnlightenVertexStream()
			? meshRenderer.EnlightenVertexStreamP
			: renderer.GameObject_C25P?.TryGetComponent<IMeshFilter>()?.MeshP;
	}
}
