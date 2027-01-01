using AssetRipper.SourceGenerated.Classes.ClassID_114;
using AssetRipper.SourceGenerated.Classes.ClassID_115;
using AssetRipper.SourceGenerated.Classes.ClassID_223;
using AssetRipper.SourceGenerated.Classes.ClassID_225;
using AssetRipper.SourceGenerated.Classes.ClassID_25;
using AssetRipper.SourceGenerated.Extensions;

namespace AssetRipper.Export.Modules.Models.Viewing.Texts;

/// <summary>
/// What an object gets from the canvases and groups above it.
/// </summary>
/// <param name="IsShown">Whether it is below a canvas, and all canvases above it are on.</param>
/// <param name="Alpha">What the groups multiply its alpha with.</param>
/// <param name="SortingLayer">The place of the sorting layer in the order of all layers.</param>
/// <param name="SortingOrder">The order in the sorting layer.</param>
internal readonly record struct CanvasPlace(bool IsShown, float Alpha, int SortingLayer, int SortingOrder)
{
	/// <summary>
	/// How many pixels a <c>Text</c> makes for one unit of the canvas. Its letters are sharper with more of them, and have the same size.
	/// </summary>
	public float PixelsPerUnit { get; init; } = 1;
}

/// <summary>
/// Finds out what the objects of a scene get from the canvases above them.
/// </summary>
/// <param name="walk">The objects of the scene.</param>
internal sealed class CanvasPlaces(SceneWalk walk)
{
	private readonly Dictionary<int, CanvasPlace> places = [];
	private Dictionary<int, int>? layers;

	/// <summary>
	/// Gets the place of an object.
	/// </summary>
	public CanvasPlace Get(int index)
	{
		Stack<int> unknown = new();
		CanvasPlace place = new(false, 1, 0, 0);
		for (int i = index; i >= 0; i = walk.Parents[i])
		{
			if (places.TryGetValue(i, out CanvasPlace known))
			{
				place = known;
				break;
			}
			unknown.Push(i);
		}
		while (unknown.TryPop(out int next))
		{
			place = GetChild(next, place);
			places.Add(next, place);
		}
		return place;
	}

	private CanvasPlace GetChild(int index, CanvasPlace parent)
	{
		CanvasPlace place = parent;
		bool isTop = index == 0 || walk.Parents[index] < 0 || walk.Places[walk.Parents[index]].Canvas is CanvasKind.None;
		foreach (ICanvas canvas in walk.Components[index].OfType<ICanvas>())
		{
			place = place with { IsShown = canvas.Enabled != 0 && (isTop || parent.IsShown) };
			if (isTop)
			{
				// The number of a canvas inside of another one does not count.
				place = place with { PixelsPerUnit = GetPixelsPerUnit(index) };
			}
			if (isTop || canvas.Has_OverrideSorting() && canvas.OverrideSorting)
			{
				place = place with { SortingOrder = canvas.SortingOrder, SortingLayer = GetLayer(canvas.Has_SortingLayerID_Int32() ? canvas.SortingLayerID_Int32 : unchecked((int)canvas.SortingLayerID_UInt32)) };
			}
		}
		foreach (ICanvasGroup group in walk.Components[index].OfType<ICanvasGroup>())
		{
			if (group.Has_Enabled() && group.Enabled == 0)
			{
				continue;
			}
			float alpha = float.IsFinite(group.Alpha) ? float.Clamp(group.Alpha, 0, 1) : 1;
			place = place with { Alpha = group.IgnoreParentGroups ? alpha : place.Alpha * alpha };
		}
		return place;
	}

	private float GetPixelsPerUnit(int index)
	{
		foreach (IMonoBehaviour behaviour in walk.Components[index].OfType<IMonoBehaviour>())
		{
			if (behaviour.Enabled != 0
				&& behaviour.TryGetScript(out IMonoScript? script)
				&& script.IsType("UnityEngine.UI", "CanvasScaler")
				&& TextFields.TryRead(behaviour)?.GetNumber("m_DynamicPixelsPerUnit", 1) is > 0 and float pixels)
			{
				return pixels;
			}
		}
		return 1;
	}

	/// <summary>
	/// A canvas only has the number of its layer. The renderers of the scene also have the place of the layer in the order.
	/// </summary>
	private int GetLayer(int id)
	{
		if (id == 0)
		{
			return 0;
		}
		if (layers is null)
		{
			layers = [];
			foreach (IRenderer renderer in walk.Components.SelectMany(static components => components.OfType<IRenderer>()))
			{
				layers.TryAdd(renderer.Has_SortingLayerID_C25_Int32() ? renderer.SortingLayerID_C25_Int32 : unchecked((int)renderer.SortingLayerID_C25_UInt32), renderer.SortingLayer_C25);
			}
		}
		return layers.GetValueOrDefault(id);
	}
}
