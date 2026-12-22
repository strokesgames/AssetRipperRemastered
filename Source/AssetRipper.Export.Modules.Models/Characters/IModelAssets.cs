using AssetRipper.SourceGenerated.Classes.ClassID_21;
using AssetRipper.SourceGenerated.Classes.ClassID_43;
using AssetRipper.SourceGenerated.Extensions;
using SharpGLTF.Materials;

namespace AssetRipper.Export.Modules.Models.Characters;

/// <summary>
/// The meshes and materials that all objects of one file share.
/// </summary>
internal interface IModelAssets
{
	/// <summary>
	/// Reads a mesh, or takes it from the cache.
	/// </summary>
	bool TryGetOrMakeMeshData(IMesh mesh, out MeshData meshData);

	/// <summary>
	/// Converts a material, or takes it from the cache. Without a material, this is the default one.
	/// </summary>
	MaterialBuilder GetOrMakeMaterial(IMaterial? material);
}
