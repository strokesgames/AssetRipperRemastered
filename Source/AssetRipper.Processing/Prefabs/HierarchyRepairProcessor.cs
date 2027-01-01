using AssetRipper.Assets;
using AssetRipper.Assets.Collections;
using AssetRipper.Assets.Generics;
using AssetRipper.Import.Skipping;
using AssetRipper.SourceGenerated;
using AssetRipper.SourceGenerated.Classes.ClassID_1;
using AssetRipper.SourceGenerated.Classes.ClassID_2;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Subclasses.ComponentPair;
using AssetRipper.SourceGenerated.Subclasses.PPtr_Transform;

namespace AssetRipper.Processing.Prefabs;

/// <summary>
/// Makes every game object and component part of at most one hierarchy without cycles, in which every object has a place.
/// </summary>
/// <remarks>
/// Unity stores the parent of a transform and the children of the parent, and the game object of a component and the components of
/// the game object, so the two sides contradict each other only in a damaged file. The later steps follow either side without checking:
/// a cycle never ends, and an object in two prefabs has two places in the exported project.
/// Where the sides differ, a connection that both sides agree on wins, and otherwise the one side that has a connection is believed.
/// This has to run before any step that follows a hierarchy. Intact files are not changed.
/// </remarks>
public sealed class HierarchyRepairProcessor : IAssetProcessor
{
	private static SkipStep ForeignEntry { get; } = new("lists an object that belongs to another one", "It was removed from the list.");
	private static SkipStep MissingOwner { get; } = new("does not name the object it belongs to", "It was connected with the object that lists it.");
	private static SkipStep MissingEntry { get; } = new("is not listed by the object it belongs to", "It was added to the list.");
	private static SkipStep SecondTransform { get; } = new("belongs to an object that has another transform", "It was disconnected from the object.");
	private static SkipStep InvalidValues { get; } = new("has a position, rotation or scale that is not a number", "It was reset.");
	private static SkipStep Cycle { get; } = new("is one of its own ancestors", "It was detached and has no parent now.");

	/// <inheritdoc/>
	public void Process(GameData gameData)
	{
		SkipReport skipped = gameData.GetSkipReport();
		List<IGameObject> gameObjects = [];
		List<IComponent> components = [];
		foreach (IUnityObjectBase asset in gameData.GameBundle.FetchAssets())
		{
			switch (asset)
			{
				case IGameObject gameObject:
					gameObjects.Add(gameObject);
					break;
				case IComponent component:
					components.Add(component);
					break;
			}
		}
		skipped.ForEach(gameObjects, SkipSteps.Hierarchy, gameObject => RepairList(gameObject, skipped));
		skipped.ForEach(components, SkipSteps.Hierarchy, component => RepairOwner(component, skipped));

		List<ITransform> transforms = components.OfType<ITransform>().ToList();
		foreach (ITransform transform in transforms.Where(TransformValues.TryReset))
		{
			skipped.Add(new SkippedItem(GetName(transform), SkippedName.OfFile(transform), InvalidValues, null));
		}
		RepairChildren(transforms, skipped);
		BreakCycles(transforms, skipped);
	}

	/// <summary>
	/// Makes every component in the list of a game object name that game object, and leaves it at most one transform.
	/// </summary>
	private static void RepairList(IGameObject gameObject, SkipReport skipped)
	{
		ITransform? ownTransform = null;
		AccessListBase<IComponentPair> pairs = gameObject.Components;
		for (int i = 0; i < pairs.Count; i++)
		{
			if (!pairs[i].Component.TryGetAsset(gameObject.Collection, out IComponent? component))
			{
				continue;
			}
			IGameObject? owner = component.GameObject_C2P;
			if (owner == gameObject)
			{
				if (IndexOf(gameObject, component) == i)
				{
					if (component is not ITransform transform)
					{
						continue;
					}
					if (ownTransform is null)
					{
						ownTransform = transform;
						continue;
					}
					// Only the hierarchy of the first one would be found from the game object.
					Report(skipped, component, SecondTransform, gameObject);
					component.GameObject_C2P = null;
					pairs.RemoveAt(i);
					i--;
					continue;
				}
			}
			else if ((owner is null || IndexOf(owner, component) < 0) && !(component is ITransform && HasOwnTransform(gameObject)))
			{
				component.GameObject_C2P = gameObject;
				Report(skipped, component, MissingOwner, gameObject);
				continue;
			}
			Report(skipped, gameObject, ForeignEntry, component);
			pairs.RemoveAt(i);
			i--;
		}
	}

	/// <summary>
	/// Makes the game object that a component names list the component.
	/// </summary>
	private static void RepairOwner(IComponent component, SkipReport skipped)
	{
		if (component.GameObject_C2P is not { } gameObject || IndexOf(gameObject, component) >= 0)
		{
			return;
		}
		if (component is ITransform && HasOwnTransform(gameObject))
		{
			Report(skipped, component, SecondTransform, gameObject);
			component.GameObject_C2P = null;
		}
		else
		{
			Report(skipped, component, MissingEntry, gameObject);
			gameObject.AddComponent((ClassIDType)component.ClassID, component);
		}
	}

	private static int IndexOf(IGameObject gameObject, IComponent component)
	{
		AccessListBase<IComponentPair> pairs = gameObject.Components;
		for (int i = 0; i < pairs.Count; i++)
		{
			if (pairs[i].Component.TryGetAsset(gameObject.Collection, out IComponent? listed) && listed == component)
			{
				return i;
			}
		}
		return -1;
	}

	/// <summary>
	/// Whether the game object lists a transform that names it.
	/// </summary>
	private static bool HasOwnTransform(IGameObject gameObject)
	{
		foreach (IComponentPair pair in gameObject.Components)
		{
			if (pair.Component.TryGetAsset(gameObject.Collection, out IComponent? listed) && listed is ITransform transform && transform.GameObject_C4P == gameObject)
			{
				return true;
			}
		}
		return false;
	}

	/// <summary>
	/// Makes every transform except the roots a child of exactly the parent that it names.
	/// </summary>
	private static void RepairChildren(List<ITransform> transforms, SkipReport skipped)
	{
		HashSet<ITransform> children = new(transforms.Count);
		List<ITransform> contradictory = [];
		foreach (ITransform parent in transforms)
		{
			bool agrees = true;
			foreach (ITransform child in parent.Children_C4P.WhereNotNull())
			{
				agrees &= child.Father_C4P == parent && children.Add(child);
			}
			if (!agrees)
			{
				contradictory.Add(parent);
			}
		}

		HashSet<ITransform> listed = [];
		foreach (ITransform parent in contradictory)
		{
			listed.Clear();
			AccessListBase<IPPtr_Transform> list = parent.Children_C4;
			for (int i = 0; i < list.Count; i++)
			{
				if (!list[i].TryGetAsset(parent.Collection, out ITransform? child) || (child.Father_C4P == parent && listed.Add(child)))
				{
					continue;
				}
				if (child.Father_C4P != parent && child != parent && children.Add(child))
				{
					child.Father_C4P = parent;
					listed.Add(child);
					Report(skipped, child, MissingOwner, parent);
					continue;
				}
				Report(skipped, parent, ForeignEntry, child);
				list.RemoveAt(i);
				i--;
			}
		}

		foreach (ITransform child in transforms)
		{
			if (child.Father_C4P is { } parent && children.Add(child))
			{
				Report(skipped, child, MissingEntry, parent);
				parent.Children_C4P.Add(child);
			}
		}
	}

	private static void BreakCycles(List<ITransform> transforms, SkipReport skipped)
	{
		// Every transform in here leads to a transform without a parent.
		HashSet<ITransform> rooted = new(transforms.Count);
		List<ITransform> path = [];
		foreach (ITransform transform in transforms)
		{
			path.Clear();
			for (ITransform? current = transform; current is not null && rooted.Add(current); current = current.Father_C4P)
			{
				path.Add(current);
			}
			// The way up ended at a transform that was passed before. If that was on this way, it is a cycle.
			if (path.Count > 0 && path[^1].Father_C4P is { } last && path.Contains(last))
			{
				Detach(FindFirstOfCycle(last), skipped);
			}
		}
	}

	/// <summary>
	/// Chooses the transform of a cycle that comes first in the game's files, so that the choice does not depend on the order in which the files are loaded.
	/// </summary>
	private static ITransform FindFirstOfCycle(ITransform member)
	{
		ITransform first = member;
		for (ITransform current = member.Father_C4P!; current != member; current = current.Father_C4P!)
		{
			int order = string.CompareOrdinal(current.Collection.Name, first.Collection.Name);
			if (order < 0 || (order == 0 && current.PathID < first.PathID))
			{
				first = current;
			}
		}
		return first;
	}

	private static void Detach(ITransform transform, SkipReport skipped)
	{
		ITransform parent = transform.Father_C4P!;
		Report(skipped, transform, Cycle, parent);
		AccessListBase<IPPtr_Transform> siblings = parent.Children_C4;
		for (int i = siblings.Count - 1; i >= 0; i--)
		{
			if (siblings[i].TryGetAsset(parent.Collection, out ITransform? sibling) && sibling == transform)
			{
				siblings.RemoveAt(i);
			}
		}
		transform.Father_C4P = null;
	}

	private static void Report(SkipReport skipped, IUnityObjectBase asset, SkipStep step, IUnityObjectBase other)
	{
		skipped.Add(new SkippedItem(GetName(asset), SkippedName.OfFile(asset), step, GetName(other)));
	}

	/// <summary>
	/// A component has no name, so the name of its game object is added.
	/// </summary>
	private static string GetName(IUnityObjectBase asset)
	{
		string name = SkippedName.Of(asset);
		return asset is IComponent { GameObject_C2P: { } gameObject } ? $"{name} of '{gameObject.Name}'" : name;
	}
}
