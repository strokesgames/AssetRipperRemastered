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
		foreach (SkinnedRenderer renderer in model.SkinnedRenderers)
		{
			SkinnedRendererFinder.TryRun(model, renderer.Transform, () => Add(model, renderer));
		}
	}

	private static void Add(CharacterModel model, SkinnedRenderer skinned)
	{
		SkinBones bones = skinned.Bones;
		CharacterMesh mesh = skinned.Mesh;
		string instanceName = skinned.IsHidden ? skinned.Name + SkinnedRenderer.HiddenSuffix : skinned.Name;
		InstanceBuilder instance;
		IReadOnlyList<ITransform> movedBy;
		if (bones.Problem == SkinProblem.None)
		{
			instance = model.Scene.AddSkinnedMesh(mesh.Builder, SkinBinding.CreateJoints(model, bones)).WithName(model.NodeNames.Add(instanceName));
			movedBy = bones.MovedBy;
		}
		else
		{
			NodeBuilder node = GetRigidNode(model, skinned.Transform, bones.Problem);
			node.Name = model.NodeNames.Add(instanceName);
			instance = model.Scene.AddRigidMesh(mesh.Builder, node);
			// In its pose from the game, the mesh is in the space of the scene, and nothing moves it.
			movedBy = bones.Problem == SkinProblem.SeveralRoots ? [] : [skinned.Transform];
		}
		if (mesh.BlendShapes is not null)
		{
			instance.Content.UseMorphing().SetValue(mesh.BlendShapes.GetTargetWeights(CharacterMeshes.GetSliders(skinned.Renderer)));
		}
		model.AddRenderer(new CharacterRenderer(skinned.Transform, skinned.Renderer, instance, movedBy, mesh.BlendShapes, skinned.IsHidden));
		Report(model.Report, skinned);
	}

	/// <summary>
	/// The node of a mesh without a skeleton. Unity takes the object of the renderer, also when the renderer has a root bone.
	/// </summary>
	private static NodeBuilder GetRigidNode(CharacterModel model, ITransform transform, SkinProblem problem)
	{
		return problem != SkinProblem.SeveralRoots && model.TryGetNode(transform, out NodeBuilder? node) ? node : new NodeBuilder();
	}

	private static void Report(CharacterReport report, SkinnedRenderer renderer)
	{
		if (renderer.Bones.Problem != SkinProblem.None)
		{
			report.Add(CharacterFinding.RigidMesh, renderer.Name, Describe(renderer.Bones.Problem));
		}
		if (renderer.Bones.HasMissingBones)
		{
			report.Add(CharacterFinding.IncompleteSkeleton, renderer.Name, "a bone does not exist any more");
		}
		if (renderer.Mesh.BlendShapeProblem is not null)
		{
			report.Add(CharacterFinding.LeftOutBlendShapes, renderer.Name, renderer.Mesh.BlendShapeProblem);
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
