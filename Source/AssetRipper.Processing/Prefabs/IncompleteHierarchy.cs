using AssetRipper.Assets;
using AssetRipper.Assets.Collections;
using AssetRipper.Import.Skipping;
using AssetRipper.SourceGenerated.Classes.ClassID_1;
using AssetRipper.SourceGenerated.Classes.ClassID_2;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using AssetRipper.SourceGenerated.Extensions;

namespace AssetRipper.Processing.Prefabs;

/// <summary>
/// Takes out the objects of a scene or prefab that could not be put together.
/// </summary>
/// <remarks>
/// Without this, each of them would be exported as a file of its own, which is of no use outside of the scene or prefab.
/// </remarks>
internal static class IncompleteHierarchy
{
	/// <summary>
	/// Takes out everything in a scene.
	/// </summary>
	/// <returns>The game objects of the scene.</returns>
	public static IReadOnlyList<IGameObject> TakeOut(SceneDefinition scene)
	{
		List<IUnityObjectBase> assets = scene.Assets.ToList();
		assets.ForEach(SkipReport.TakeOut);
		return assets.OfType<IGameObject>().ToList();
	}

	/// <summary>
	/// Takes out the whole hierarchy that contains a game object.
	/// </summary>
	/// <param name="member">The game object, or null if it is missing.</param>
	public static void TakeOut(IGameObject? member)
	{
		if (member is null)
		{
			return;
		}
		HashSet<IUnityObjectBase> hierarchy = [];
		Stack<IGameObject> remaining = new([member]);
		while (remaining.TryPop(out IGameObject? gameObject))
		{
			if (!hierarchy.Add(gameObject))
			{
				continue;
			}
			foreach (IComponent component in gameObject.GetComponentAccessList().WhereNotNull())
			{
				hierarchy.Add(component);
				if (component is ITransform transform)
				{
					foreach (ITransform neighbor in transform.Children_C4P.Append(transform.Father_C4P).WhereNotNull())
					{
						if (neighbor.GameObject_C4P is { } next)
						{
							remaining.Push(next);
						}
					}
				}
			}
		}
		foreach (IUnityObjectBase asset in hierarchy)
		{
			SkipReport.TakeOut(asset);
		}
	}
}
