using AssetRipper.Assets.Collections;
using AssetRipper.Import.Skipping;
using AssetRipper.SourceGenerated;
using AssetRipper.SourceGenerated.Classes.ClassID_1;
using AssetRipper.SourceGenerated.Classes.ClassID_2;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using AssetRipper.SourceGenerated.Extensions;

namespace AssetRipper.Processing.Prefabs;

/// <summary>
/// Gives a transform whose game object could not be read a new game object.
/// </summary>
/// <remarks>
/// Unity cannot load a transform without a game object, and the children of the transform would be lost with it.
/// The other components of the object still name it, so they are connected with the new one.
/// </remarks>
internal static class MissingGameObjects
{
	private static SkipStep MissingObject { get; } = new("belongs to a game object that is missing", "A new game object without the original name, layer and tag takes its place.");

	/// <summary>
	/// Adds the missing game objects.
	/// </summary>
	/// <param name="gameData">The game.</param>
	/// <param name="getCollection">Gets the collection for a new asset that belongs to the same scene or prefab as the given component.</param>
	public static void Add(GameData gameData, Func<IComponent, ProcessedAssetCollection> getCollection)
	{
		List<ITransform> transforms = gameData.GameBundle.FetchAssets().OfType<ITransform>().Where(transform => transform.GameObject_C4P is null).ToList();
		if (transforms.Count == 0)
		{
			return;
		}

		ILookup<(AssetCollection?, long), IComponent> components = gameData.GameBundle.FetchAssets()
			.OfType<IComponent>()
			.Where(component => component is not ITransform && component.GameObject_C2.PathID != 0 && component.GameObject_C2P is null)
			.ToLookup(GetOwner);
		HashSet<IComponent> connected = [];
		gameData.GetSkipReport().ForEach(transforms, SkipSteps.Hierarchy, transform =>
		{
			gameData.GetSkipReport().Add(new SkippedItem(SkippedName.Of(transform), SkippedName.OfFile(transform), MissingObject, null));
			(AssetCollection?, long) owner = GetOwner(transform);
			IGameObject gameObject = getCollection(transform).CreateGameObject();
			gameObject.Name = $"Missing GameObject {owner.Item2}";
			gameObject.TagString = "Untagged";
			gameObject.SetIsActive(true);
			Connect(gameObject, transform);
			foreach (IComponent component in components[owner].Where(connected.Add))
			{
				Connect(gameObject, component);
			}
		});
	}

	private static void Connect(IGameObject gameObject, IComponent component)
	{
		component.GameObject_C2P = gameObject;
		gameObject.AddComponent((ClassIDType)component.ClassID, component);
	}

	/// <summary>
	/// The file and the path ID of the game object that a component names.
	/// </summary>
	private static (AssetCollection?, long) GetOwner(IComponent component)
	{
		int file = component.GameObject_C2.FileID;
		IReadOnlyList<AssetCollection?> files = component.Collection.Dependencies;
		return (file >= 0 && file < files.Count ? files[file] : null, component.GameObject_C2.PathID);
	}
}
