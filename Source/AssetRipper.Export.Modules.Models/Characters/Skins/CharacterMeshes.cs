using AssetRipper.Numerics;
using AssetRipper.SourceGenerated.Classes.ClassID_137;
using AssetRipper.SourceGenerated.Classes.ClassID_21;
using AssetRipper.SourceGenerated.Classes.ClassID_43;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Subclasses.SubMesh;
using SharpGLTF.Geometry;
using SharpGLTF.Materials;

namespace AssetRipper.Export.Modules.Models.Characters.Skins;

/// <summary>
/// Makes the meshes of the skinned renderers in one file. Equal renderers share one mesh.
/// </summary>
/// <param name="assets">The meshes and materials of the file.</param>
/// <param name="isScene">Whether the file is a scene, and not a prefab.</param>
internal sealed class CharacterMeshes(IModelAssets assets, bool isScene)
{
	private readonly Dictionary<IMesh, List<(MeshVariant Variant, CharacterMesh Mesh)>> meshes = new();
	private readonly Dictionary<IMesh, (BlendShapes? Shapes, string? Problem)> blendShapes = new();

	/// <summary>
	/// Makes the mesh of a renderer, or takes that of an equal one.
	/// </summary>
	/// <remarks>
	/// Without a skeleton, the mesh is in the space of the renderer. Only when the bones have several roots, it is in its pose from
	/// the game and in the space of the file.
	/// </remarks>
	/// <param name="renderer">The renderer, which has a mesh.</param>
	/// <param name="meshData">The mesh of the renderer.</param>
	/// <param name="bones">What moves the mesh.</param>
	/// <param name="isHidden">Whether the game does not show the renderer.</param>
	public CharacterMesh GetOrMake(ISkinnedMeshRenderer renderer, MeshData meshData, SkinBones bones, bool isHidden)
	{
		IMesh mesh = renderer.MeshP!;
		// When a clip moves the shapes of a skinned mesh, Blender gives the object the name of the mesh. So the mesh needs the mark
		// of a hidden object as well.
		bool isMarked = isHidden && BlendShapes.AreIn(mesh);
		MeshVariant variant = new(renderer.MaterialsP.ToArray(), GetSliders(renderer), isMarked, bones.Problem == SkinProblem.None, bones.JointsByBone);
		return bones.Problem == SkinProblem.SeveralRoots ? MakeBaked(renderer, meshData, variant) : GetOrMake(mesh, meshData, variant);
	}

	/// <summary>
	/// Makes a mesh in its pose from the game, which no other renderer shares.
	/// </summary>
	private CharacterMesh MakeBaked(ISkinnedMeshRenderer renderer, MeshData meshData, MeshVariant variant)
	{
		(BlendShapes? shapes, string? problem) = GetBlendShapes(renderer.MeshP!, meshData);
		MeshData baked = PoseBaker.Bake(renderer, meshData, isScene, ref shapes);
		return Make(renderer.MeshP!, baked, variant, shapes, problem);
	}

	private CharacterMesh GetOrMake(IMesh mesh, MeshData meshData, MeshVariant variant)
	{
		if (!meshes.TryGetValue(mesh, out List<(MeshVariant Variant, CharacterMesh Mesh)>? variants))
		{
			variants = [];
			meshes.Add(mesh, variants);
		}
		foreach ((MeshVariant otherVariant, CharacterMesh otherMesh) in variants)
		{
			if (otherVariant.IsEqualTo(variant))
			{
				return otherMesh;
			}
		}

		(BlendShapes? shapes, string? problem) = GetBlendShapes(mesh, meshData);
		CharacterMesh result = Make(mesh, variant.ApplyTo(meshData), variant, shapes, problem);
		variants.Add((variant, result));
		return result;
	}

	private CharacterMesh Make(IMesh mesh, MeshData meshData, MeshVariant variant, BlendShapes? shapes, string? problem)
	{
		IMaterial?[] materials = variant.Materials;
		(ISubMesh, MaterialBuilder)[] subMeshes = mesh.SubMeshes.Select((subMesh, i) => (subMesh, assets.GetOrMakeMaterial(i < materials.Length ? materials[i] : null))).ToArray();
		MorphTargetWriter? writer = shapes is null ? null : new(shapes);
		IMeshBuilder<MaterialBuilder> builder = GlbSubMeshBuilder.BuildSubMeshes(subMeshes, mesh.Is16BitIndices(), MeshPreparation.Prepare(meshData, shapes), Transformation.Identity, Transformation.Identity, writer);
		builder.Name = variant.IsHidden ? mesh.Name + SkinnedRenderer.HiddenSuffix : mesh.Name;
		if (writer is null || !writer.TryFinish(builder))
		{
			return new CharacterMesh(builder, null, writer?.Problem ?? problem);
		}
		return new CharacterMesh(builder, shapes!.Layout, problem ?? writer.Problem);
	}

	private (BlendShapes? Shapes, string? Problem) GetBlendShapes(IMesh mesh, MeshData meshData)
	{
		if (!blendShapes.TryGetValue(mesh, out (BlendShapes? Shapes, string? Problem) result))
		{
			result.Shapes = BlendShapes.Read(mesh, meshData.Vertices.Length, out result.Problem);
			blendShapes.Add(mesh, result);
		}
		return result;
	}

	/// <summary>
	/// The positions of the blend shapes. Zeros at the end can be missing.
	/// </summary>
	public static float[] GetSliders(ISkinnedMeshRenderer renderer) => renderer.Has_BlendShapeWeights() ? renderer.BlendShapeWeights.ToArray() : [];
}
