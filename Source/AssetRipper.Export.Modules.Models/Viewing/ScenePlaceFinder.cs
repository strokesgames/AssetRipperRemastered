using AssetRipper.SourceGenerated.Classes.ClassID_223;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using AssetRipper.SourceGenerated.Extensions;

namespace AssetRipper.Export.Modules.Models.Viewing;

/// <summary>
/// Finds the places of single objects, also of some that are in no scene.
/// </summary>
/// <remarks>
/// The bones of a character have most of their parents in common, so every place is only calculated once.
/// </remarks>
internal sealed class ScenePlaceFinder
{
	private readonly Dictionary<ITransform, ScenePlace> places = new(ReferenceEqualityComparer.Instance);

	/// <summary>
	/// Finds the place of an object.
	/// </summary>
	public ScenePlace Find(ITransform transform)
	{
		ScenePlace place = ScenePlace.Top;
		Stack<ITransform> unknown = new();
		foreach (ITransform current in transform.GetWithParents())
		{
			if (places.TryGetValue(current, out ScenePlace known))
			{
				place = known;
				break;
			}
			unknown.Push(current);
		}
		while (unknown.TryPop(out ITransform? child))
		{
			place = place.GetChild(child, child.GameObject_C4P?.TryGetComponent<ICanvas>());
			places.Add(child, place);
		}
		return place;
	}
}
