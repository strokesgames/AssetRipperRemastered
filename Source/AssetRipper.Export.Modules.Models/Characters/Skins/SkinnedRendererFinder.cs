using AssetRipper.Import.Logging;
using AssetRipper.SourceGenerated.Classes.ClassID_1;
using AssetRipper.SourceGenerated.Classes.ClassID_137;
using AssetRipper.SourceGenerated.Classes.ClassID_25;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using AssetRipper.SourceGenerated.Extensions;

namespace AssetRipper.Export.Modules.Models.Characters.Skins;

/// <summary>
/// Finds the skinned renderers that belong into a file, and their bones. All others get an entry in the report.
/// </summary>
internal static class SkinnedRendererFinder
{
	/// <summary>
	/// The reason for everything that is off, as the end of a sentence that starts with "because".
	/// </summary>
	public const string HiddenReason = "the game does not show the renderer";

	private const string LowerDetailReason = "the game shows a more detailed one from close up";

	/// <param name="model">The file, with all its nodes.</param>
	public static IReadOnlyList<SkinnedRenderer> Find(CharacterModel model)
	{
		// A file cannot tell Blender to hide something, so the renderers of a scene would lie on top of each other.
		HashSet<IRenderer> lowerDetails = model.IsScene ? DetailLevels.FindLower(model.Transforms) : [];
		List<SkinnedRenderer> result = [];
		foreach (ITransform transform in model.Transforms)
		{
			IGameObject gameObject = transform.GameObject_C4P!;
			if (!gameObject.TryGetComponent(out ISkinnedMeshRenderer? renderer))
			{
				continue;
			}
			TryRun(model, transform, () =>
			{
				if (Find(model, transform, renderer, lowerDetails.Contains(renderer), out string? reason) is { } found)
				{
					result.Add(found);
				}
				else
				{
					model.Report.Add(CharacterFinding.LeftOutMesh, gameObject.Name, reason!);
				}
			});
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
			model.Report.Add(CharacterFinding.LeftOutMesh, name, "of an error");
			return false;
		}
	}

	private static SkinnedRenderer? Find(CharacterModel model, ITransform transform, ISkinnedMeshRenderer renderer, bool isLowerDetail, out string? reason)
	{
		bool isHidden = !renderer.IsShown();
		if (isHidden && model.IsScene)
		{
			reason = HiddenReason;
			return null;
		}
		if (isLowerDetail)
		{
			reason = LowerDetailReason;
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
		reason = null;
		return new SkinnedRenderer(transform, renderer, meshData, SkinBones.Find(model, renderer, meshData), isHidden);
	}
}
