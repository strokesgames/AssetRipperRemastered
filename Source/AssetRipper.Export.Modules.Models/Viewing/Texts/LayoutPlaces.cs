using AssetRipper.SourceGenerated.Classes.ClassID_114;
using AssetRipper.SourceGenerated.Classes.ClassID_115;
using AssetRipper.SourceGenerated.Classes.ClassID_224;
using AssetRipper.SourceGenerated.Extensions;
using System.Numerics;

namespace AssetRipper.Export.Modules.Models.Viewing.Texts;

/// <summary>
/// Finds the objects whose place or size the game calculates while it runs, because they are in a layout group or fit their content.
/// </summary>
/// <remarks>
/// Unity writes 0 into the file for everything that a layout sets. All children of a group are at the same place then, and their texts would stand on
/// top of each other.
/// </remarks>
/// <param name="walk">The objects of the scene.</param>
internal sealed class LayoutPlaces(SceneWalk walk)
{
	private const string UnityNamespace = "UnityEngine.UI";

	private readonly Dictionary<int, bool> known = [];

	/// <summary>
	/// Whether the file does not have the place or the size of an object, or of one above it.
	/// </summary>
	public bool IsCalculated(int index)
	{
		Stack<int> unknown = new();
		bool result = false;
		for (int i = index; i >= 0 && walk.Places[i].Canvas is not CanvasKind.None; i = walk.Parents[i])
		{
			if (known.TryGetValue(i, out result))
			{
				break;
			}
			unknown.Push(i);
		}
		while (unknown.TryPop(out int next))
		{
			result = result || IsInGroup(next) || FitsContent(next);
			known.Add(next, result);
		}
		return result;
	}

	private bool IsInGroup(int index)
	{
		return walk.Parents[index] is >= 0 and int parent
			&& walk.Transforms[index] is IRectTransform transform
			&& transform.AnchorMin.CastToStruct() == Vector2.Zero
			&& transform.AnchorMax.CastToStruct() == Vector2.Zero
			&& transform.Has_AnchoredPosition()
			&& transform.AnchoredPosition.CastToStruct() == Vector2.Zero
			&& FindScripts(parent, "HorizontalLayoutGroup", "VerticalLayoutGroup", "GridLayoutGroup").Any()
			&& !FindScripts(index, "LayoutElement").Any(static element => TextFields.TryRead(element)?.GetFlag("m_IgnoreLayout") ?? false);
	}

	private bool FitsContent(int index)
	{
		Vector2 size = walk.Places[index].Rect.Size;
		return (size.X == 0 || size.Y == 0)
			&& FindScripts(index, "ContentSizeFitter")
				.Select(TextFields.TryRead)
				.Any(fields => fields is { } fitter && (size.X == 0 && fitter.GetInteger("m_HorizontalFit") != 0 || size.Y == 0 && fitter.GetInteger("m_VerticalFit") != 0));
	}

	/// <summary>
	/// Finds the components of an object that are on and have one of these names.
	/// </summary>
	private IEnumerable<IMonoBehaviour> FindScripts(int index, params string[] names)
	{
		return walk.Components[index]
			.OfType<IMonoBehaviour>()
			.Where(behaviour => behaviour.Enabled != 0 && behaviour.TryGetScript(out IMonoScript? script) && names.Any(name => script.IsType(UnityNamespace, name)));
	}
}
