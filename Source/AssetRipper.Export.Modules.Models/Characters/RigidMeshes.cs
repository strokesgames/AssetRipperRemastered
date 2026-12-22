using AssetRipper.SourceGenerated.Classes.ClassID_43;
using SharpGLTF.Geometry;
using SharpGLTF.Materials;

namespace AssetRipper.Export.Modules.Models.Characters;

/// <summary>
/// The meshes without a skeleton in one file. Objects with the same mesh and materials share one.
/// </summary>
/// <remarks>
/// Without this, every object brings its own copy, and a scene with hundreds of equal lamps or chairs becomes many times larger.
/// </remarks>
internal sealed class RigidMeshes
{
	private readonly Dictionary<IMesh, List<(MaterialBuilder[] Materials, IMeshBuilder<MaterialBuilder> Builder)>> meshes = new();

	/// <param name="mesh">The mesh of the game.</param>
	/// <param name="materials">The material of each part of the mesh.</param>
	/// <param name="make">Converts the mesh when no object had it with these materials.</param>
	public IMeshBuilder<MaterialBuilder> GetOrMake(IMesh mesh, IEnumerable<MaterialBuilder> materials, Func<IMeshBuilder<MaterialBuilder>> make)
	{
		if (!meshes.TryGetValue(mesh, out List<(MaterialBuilder[] Materials, IMeshBuilder<MaterialBuilder> Builder)>? variants))
		{
			variants = [];
			meshes.Add(mesh, variants);
		}

		MaterialBuilder[] key = materials.ToArray();
		foreach ((MaterialBuilder[] otherKey, IMeshBuilder<MaterialBuilder> otherBuilder) in variants)
		{
			if (key.SequenceEqual(otherKey, ReferenceEqualityComparer.Instance))
			{
				return otherBuilder;
			}
		}
		IMeshBuilder<MaterialBuilder> builder = make();
		variants.Add((key, builder));
		return builder;
	}
}
