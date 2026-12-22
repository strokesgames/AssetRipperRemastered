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
internal sealed class CharacterMeshes(IModelAssets assets)
{
	private readonly Dictionary<IMesh, List<(MeshVariant Variant, CharacterMesh Mesh)>> meshes = new();
	private readonly Dictionary<IMesh, (BlendShapes? Shapes, string? Problem)> blendShapes = new();

	/// <summary>
	/// The mesh of a renderer with a skeleton.
	/// </summary>
	public CharacterMesh GetSkinned(SkinnedRenderer renderer, SkinBinding binding) => GetOrMake(renderer, true, binding.JointsByBone);

	/// <summary>
	/// The mesh of a renderer without a skeleton, in the space of the renderer.
	/// </summary>
	public CharacterMesh GetRigid(SkinnedRenderer renderer) => GetOrMake(renderer, false, null);

	/// <summary>
	/// The mesh of a renderer without a skeleton, in its pose from the game and in the space of the file. No other renderer shares it.
	/// </summary>
	public CharacterMesh MakeBaked(SkinnedRenderer renderer, bool isScene)
	{
		(BlendShapes? shapes, string? problem) = GetBlendShapes(renderer.Renderer.MeshP!, renderer.MeshData);
		MeshData baked = PoseBaker.Bake(renderer.Renderer, renderer.MeshData, isScene, ref shapes);
		return Make(renderer.Renderer.MeshP!, baked, CreateVariant(renderer, false, null), shapes, problem);
	}

	private static MeshVariant CreateVariant(SkinnedRenderer renderer, bool isSkinned, int[]? jointsByBone)
	{
		// When a clip moves the shapes of a skinned mesh, Blender gives the object the name of the mesh. So the mesh needs the mark
		// of a hidden object as well.
		bool isMarked = renderer.IsHidden && BlendShapes.AreIn(renderer.Renderer.MeshP!);
		return new MeshVariant(renderer.Renderer.MaterialsP.ToArray(), GetSliders(renderer.Renderer), isMarked, isSkinned, jointsByBone);
	}

	private CharacterMesh GetOrMake(SkinnedRenderer renderer, bool isSkinned, int[]? jointsByBone)
	{
		MeshVariant variant = CreateVariant(renderer, isSkinned, jointsByBone);
		IMesh mesh = renderer.Renderer.MeshP!;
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

		(BlendShapes? shapes, string? problem) = GetBlendShapes(mesh, renderer.MeshData);
		CharacterMesh result = Make(mesh, variant.ApplyTo(renderer.MeshData), variant, shapes, problem);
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
