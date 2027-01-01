using AssetRipper.Import.Logging;
using AssetRipper.SourceGenerated.Classes.ClassID_1;
using AssetRipper.SourceGenerated.Classes.ClassID_137;
using AssetRipper.SourceGenerated.Classes.ClassID_25;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using AssetRipper.SourceGenerated.Extensions;
using SharpGLTF.Scenes;

namespace AssetRipper.Export.Modules.Models.Characters.Skins;

/// <summary>
/// Finds the skinned renderers that belong into a file, with their bones and meshes. All others get an entry in the report.
/// </summary>
/// <param name="model">The file, with all its nodes and the meshes that have no skeleton in the game.</param>
internal sealed class SkinnedRendererFinder(CharacterModel model)
{
	/// <summary>
	/// The reason for everything that is off, as the end of a sentence that starts with "because".
	/// </summary>
	public const string HiddenReason = "the game does not show the renderer";

	private const string LowerDetailReason = "the game shows a more detailed one from close up";

	private readonly CharacterMeshes meshes = new(model.Assets, model.IsScene);

	/// <summary>
	/// Every renderer that was converted so far, with null for those that cannot be in the file.
	/// </summary>
	private readonly Dictionary<ISkinnedMeshRenderer, SkinnedRenderer?> results = new();

	/// <remarks>
	/// The meshes are made here and not when they are added. Only then it is known which of them have something to draw, and this
	/// decides about the levels of detail and about the last mesh of a skeleton, see <see cref="BindPose"/>.
	/// </remarks>
	public IReadOnlyList<SkinnedRenderer> Find()
	{
		// A file cannot tell Blender to hide something, so the renderers of a scene would lie on top of each other.
		HashSet<IRenderer> lowerDetails = model.IsScene ? FindLowerDetails() : [];
		List<SkinnedRenderer> result = [];
		foreach (ITransform transform in model.Transforms)
		{
			IGameObject gameObject = transform.GameObject_C4P!;
			if (!gameObject.TryGetComponent(out ISkinnedMeshRenderer? renderer))
			{
				continue;
			}
			if (lowerDetails.Contains(renderer))
			{
				model.Report.Add(CharacterFinding.LeftOutMesh, gameObject.Name, LowerDetailReason);
			}
			else if (TryConvert(transform, renderer, out SkinnedRenderer? converted))
			{
				result.Add(converted);
			}
		}
		return result;
	}

	/// <summary>
	/// Does something for one renderer. An error does not affect the others.
	/// </summary>
	/// <returns>False when there was an error, which is in the report then.</returns>
	public static bool TryRun(CharacterModel model, ITransform transform, Action action)
	{
		try
		{
			action();
			return true;
		}
		catch (Exception ex) when (ExportFailure.IsLimitedToOneCollection(ex))
		{
			string name = transform.GameObject_C4P!.Name;
			Logger.Error(LogCategory.Export, $"The skinned mesh of '{name}' could not be converted.", ex);
			model.Report.Add(CharacterFinding.LeftOutMesh, name, CharacterReport.ErrorReason);
			return false;
		}
	}

	private HashSet<IRenderer> FindLowerDetails()
	{
		HashSet<NodeBuilder> nodesWithMesh = model.Scene.Instances
			.Select(instance => instance.Content)
			.OfType<RigidTransformer>()
			.Where(content => content.GetGeometryAsset() is { IsEmpty: false })
			.Select(content => content.Transform)
			.ToHashSet();
		return DetailLevels.FindLower(model.Transforms, IsInFile);

		bool IsInFile(IRenderer renderer)
		{
			return renderer.GameObject_C2P?.GetTransform() is { } transform
				&& model.TryGetNode(transform, out NodeBuilder? node)
				&& (nodesWithMesh.Contains(node) || renderer is ISkinnedMeshRenderer skinned && TryConvert(transform, skinned, out _));
		}
	}

	/// <summary>
	/// Converts a renderer when this is asked for the first time. If it cannot be in the file, the reason goes into the report.
	/// </summary>
	private bool TryConvert(ITransform transform, ISkinnedMeshRenderer renderer, [NotNullWhen(true)] out SkinnedRenderer? result)
	{
		if (!results.TryGetValue(renderer, out result))
		{
			SkinnedRenderer? converted = null;
			TryRun(model, transform, () =>
			{
				converted = Convert(transform, renderer, out string? reason);
				if (converted is null)
				{
					model.Report.Add(CharacterFinding.LeftOutMesh, transform.GameObject_C4P!.Name, reason!);
				}
			});
			result = converted;
			results.Add(renderer, result);
		}
		return result is not null;
	}

	private SkinnedRenderer? Convert(ITransform transform, ISkinnedMeshRenderer renderer, out string? reason)
	{
		bool isHidden = !renderer.IsShown();
		if (isHidden && model.IsScene)
		{
			reason = HiddenReason;
			return null;
		}
		if (renderer.MeshP is not { } mesh)
		{
			reason = "the renderer has no mesh";
			return null;
		}
		if (!mesh.IsSet() || !model.Assets.TryGetOrMakeMeshData(mesh, out MeshData meshData))
		{
			reason = "the mesh has no data";
			return null;
		}
		SkinBones bones = SkinBones.Find(model, renderer, meshData);
		CharacterMesh characterMesh = meshes.GetOrMake(renderer, meshData, bones, isHidden);
		if (characterMesh.Builder.IsEmpty)
		{
			reason = "the mesh has nothing to draw";
			return null;
		}
		reason = null;
		return new SkinnedRenderer(transform, renderer, bones, characterMesh, isHidden);
	}
}
