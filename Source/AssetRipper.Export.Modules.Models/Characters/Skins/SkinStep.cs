using AssetRipper.SourceGenerated.Classes.ClassID_4;
using SharpGLTF.Scenes;

namespace AssetRipper.Export.Modules.Models.Characters.Skins;

/// <summary>
/// Adds the skinned renderers of a file, with their skeletons and blend shapes.
/// </summary>
internal sealed class SkinStep : ICharacterStep
{
	public void AddTo(CharacterModel model)
	{
		CharacterMeshes meshes = new(model.Assets);
		foreach (SkinnedRenderer renderer in model.SkinnedRenderers)
		{
			SkinnedRendererFinder.TryRun(model, renderer.Transform, () => Add(model, meshes, renderer));
		}
	}

	private static void Add(CharacterModel model, CharacterMeshes meshes, SkinnedRenderer skinned)
	{
		SkinBones bones = skinned.Bones;
		SkinBinding? binding = bones.Problem == SkinProblem.None ? new SkinBinding(model, bones) : null;
		CharacterMesh characterMesh = bones.Problem switch
		{
			SkinProblem.None => meshes.GetSkinned(skinned, binding!),
			SkinProblem.SeveralRoots => meshes.MakeBaked(skinned, model.IsScene),
			_ => meshes.GetRigid(skinned),
		};
		if (characterMesh.Builder.IsEmpty)
		{
			model.Report.Add(CharacterFinding.LeftOutMesh, skinned.Name, "the mesh has nothing to draw");
			return;
		}

		string instanceName = skinned.IsHidden ? skinned.Name + SkinnedRenderer.HiddenSuffix : skinned.Name;
		InstanceBuilder instance;
		IReadOnlyList<ITransform> movedBy;
		if (binding is not null)
		{
			instance = model.Scene.AddSkinnedMesh(characterMesh.Builder, binding.Joints).WithName(model.NodeNames.Add(instanceName));
			movedBy = bones.MovedBy;
		}
		else
		{
			NodeBuilder node = GetRigidNode(model, skinned.Transform, bones.Problem);
			node.Name = model.NodeNames.Add(instanceName);
			instance = model.Scene.AddRigidMesh(characterMesh.Builder, node);
			// In its pose from the game, the mesh is in the space of the scene, and nothing moves it.
			movedBy = bones.Problem == SkinProblem.SeveralRoots ? [] : [skinned.Transform];
		}
		if (characterMesh.BlendShapes is not null)
		{
			instance.Content.UseMorphing().SetValue(characterMesh.BlendShapes.GetTargetWeights(CharacterMeshes.GetSliders(skinned.Renderer)));
		}
		model.AddRenderer(new CharacterRenderer(skinned.Transform, skinned.Renderer, instance, movedBy, characterMesh.BlendShapes, skinned.IsHidden));
		Report(model.Report, skinned, characterMesh);
	}

	/// <summary>
	/// The node of a mesh without a skeleton. Unity takes the object of the renderer, also when the renderer has a root bone.
	/// </summary>
	private static NodeBuilder GetRigidNode(CharacterModel model, ITransform transform, SkinProblem problem)
	{
		return problem != SkinProblem.SeveralRoots && model.TryGetNode(transform, out NodeBuilder? node) ? node : new NodeBuilder();
	}

	private static void Report(CharacterReport report, SkinnedRenderer renderer, CharacterMesh mesh)
	{
		if (renderer.Bones.Problem != SkinProblem.None)
		{
			report.Add(CharacterFinding.RigidMesh, renderer.Name, Describe(renderer.Bones.Problem));
		}
		if (renderer.Bones.HasMissingBones)
		{
			report.Add(CharacterFinding.IncompleteSkeleton, renderer.Name, "a bone does not exist any more");
		}
		if (mesh.BlendShapeProblem is not null)
		{
			report.Add(CharacterFinding.LeftOutBlendShapes, renderer.Name, mesh.BlendShapeProblem);
		}
		if (renderer.IsHidden)
		{
			report.Add(CharacterFinding.HiddenMesh, renderer.Name, SkinnedRendererFinder.HiddenReason);
		}
	}

	private static string Describe(SkinProblem problem)
	{
		return problem switch
		{
			SkinProblem.NoWeights => "the mesh has no weights",
			SkinProblem.NoBones => "the game does not store which objects are the bones",
			SkinProblem.MissingBones => "none of the bones exists any more",
			SkinProblem.UnknownBone => "a vertex belongs to a bone that the renderer does not have",
			SkinProblem.DamagedData => "a weight or a bind matrix is damaged",
			SkinProblem.SeveralRoots => "the bones do not have a common parent",
			_ => throw new ArgumentOutOfRangeException(nameof(problem), problem, null),
		};
	}
}
