using AssetRipper.Export.Modules.Models.Characters.Skins;
using AssetRipper.Import.Logging;
using AssetRipper.Numerics;
using AssetRipper.SourceGenerated.Classes.ClassID_43;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Subclasses.SubMesh;
using SharpGLTF.Geometry;
using SharpGLTF.Materials;
using SharpGLTF.Scenes;

namespace AssetRipper.Export.Modules.Models;

public static class GlbMeshBuilder
{
	public static SceneBuilder Build(IMesh mesh)
	{
		SceneBuilder sceneBuilder = new();
		MaterialBuilder material = new MaterialBuilder("DefaultMaterial");

		AddMeshToScene(sceneBuilder, material, mesh);

		return sceneBuilder;
	}

	/// <summary>
	/// Builds the same scene as <see cref="Build"/>, with the blend shapes of the mesh.
	/// </summary>
	/// <returns>False when the mesh has no blend shapes that can be used.</returns>
	public static bool TryBuildWithBlendShapes(IMesh mesh, [NotNullWhen(true)] out SceneBuilder? sceneBuilder)
	{
		sceneBuilder = null;
		try
		{
			if (!BlendShapes.AreIn(mesh) || !MeshData.TryMakeFromMesh(mesh, out MeshData meshData))
			{
				return false;
			}

			BlendShapes? blendShapes = BlendShapes.Read(mesh, meshData.Vertices.Length, out string? problem);
			LogBlendShapeProblem(mesh, problem);
			if (blendShapes is null)
			{
				return false;
			}

			SceneBuilder result = new();
			AddMeshToScene(result, new MaterialBuilder("DefaultMaterial"), mesh, blendShapes);
			sceneBuilder = result;
			return true;
		}
		catch (Exception ex) when (ex is OutOfMemoryException || ExportFailure.IsLimitedToOneCollection(ex))
		{
			// Without the shapes, the mesh needs much less memory.
			Logger.Error(LogCategory.Export, $"The blend shapes of the mesh '{mesh.Name}' could not be converted.", ex);
			return false;
		}
	}

	private static bool AddMeshToScene(SceneBuilder sceneBuilder, MaterialBuilder material, IMesh mesh, BlendShapes? blendShapes = null)
	{
		if (MeshData.TryMakeFromMesh(mesh, out MeshData meshData))
		{
			if (blendShapes is not null)
			{
				meshData = MeshPreparation.Prepare(meshData, blendShapes);
			}
			else
			{
				meshData = MeshPreparation.RepairDirections(meshData);
			}
			NodeBuilder rootNodeForMesh = new NodeBuilder(mesh.Name);
			sceneBuilder.AddNode(rootNodeForMesh);

			(ISubMesh, MaterialBuilder)[] subMeshes = new (ISubMesh, MaterialBuilder)[1];

			for (int submeshIndex = 0; submeshIndex < mesh.SubMeshes.Count; submeshIndex++)
			{
				ISubMesh subMesh = mesh.SubMeshes[submeshIndex];
				subMeshes[0] = (subMesh, material);

				MorphTargetWriter? morphTargets = blendShapes is null ? null : new(blendShapes);
				IMeshBuilder<MaterialBuilder> subMeshBuilder = GlbSubMeshBuilder.BuildSubMeshes(subMeshes, mesh.Is16BitIndices(), meshData, Transformation.Identity, Transformation.Identity, morphTargets);
				if (morphTargets is not null && morphTargets.TryFinish(subMeshBuilder))
				{
					LogBlendShapeProblem(mesh, morphTargets.Problem);
				}
				NodeBuilder subMeshNode = rootNodeForMesh.CreateNode($"SubMesh_{submeshIndex}");
				sceneBuilder.AddRigidMesh(subMeshBuilder, subMeshNode);
			}
			return true;
		}
		return false;
	}

	private static void LogBlendShapeProblem(IMesh mesh, string? problem)
	{
		if (problem is not null)
		{
			Logger.Warning(LogCategory.Export, $"The mesh '{mesh.Name}' lacks blend shapes because {problem}.");
		}
	}
}
