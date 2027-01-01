using AssetRipper.SourceGenerated.Classes.ClassID_187;
using AssetRipper.SourceGenerated.Classes.ClassID_25;
using AssetRipper.SourceGenerated.Classes.ClassID_43;

namespace AssetRipper.Export.Modules.Models.Viewing;

/// <summary>
/// Says which layers of a texture array are on an object. The mesh is only read once, whatever number of materials the object has.
/// </summary>
/// <param name="renderer">The renderer.</param>
/// <param name="mesh">The mesh of the renderer, or null when it has none.</param>
public sealed class TextureLayers(IRenderer renderer, IMesh? mesh)
{
	private readonly Dictionary<int, ILookup<int, int>> layersOfMesh = new();

	/// <summary>
	/// Finds the layers in the picture of one material of the renderer.
	/// </summary>
	/// <param name="place">The place of the material in the list of the renderer.</param>
	/// <param name="look">The look of the material.</param>
	/// <returns>The numbers of the layers, or none when the picture is not in a texture array.</returns>
	public IReadOnlyList<int> Find(int place, ViewerMaterial look)
	{
		if (look.Texture is not { Texture: ITexture2DArray array } texture)
		{
			return [];
		}
		if (look.LayerCoordinate is { } coordinate && mesh is not null && DrawableFinder.GetSubMeshes(renderer, mesh) is { Length: > 0 } subMeshes)
		{
			int subMesh = subMeshes[int.Min(place, subMeshes.Length - 1)];
			int[] layers = GetLayers(mesh, coordinate)[subMesh].Select(layer => MaterialReader.GetLayer(array, layer)).Distinct().ToArray();
			if (layers.Length > 0)
			{
				return layers;
			}
		}
		return [texture.Layer];
	}

	/// <summary>
	/// Gets the layers by the number of the submesh.
	/// </summary>
	private ILookup<int, int> GetLayers(IMesh mesh, int coordinate)
	{
		if (!layersOfMesh.TryGetValue(coordinate, out ILookup<int, int>? layers))
		{
			layers = Read(mesh, coordinate).ToLookup(static part => part.SubMesh, static part => part.Layer);
			layersOfMesh.Add(coordinate, layers);
		}
		return layers;
	}

	private static IReadOnlyList<MeshLayerPart> Read(IMesh mesh, int coordinate)
	{
		try
		{
			return MeshLayers.Read(mesh, coordinate);
		}
		catch (Exception)
		{
			// The mesh is damaged. The picture has the layer of the material then.
			return [];
		}
	}
}
