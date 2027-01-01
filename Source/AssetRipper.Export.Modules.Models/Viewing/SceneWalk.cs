using AssetRipper.SourceGenerated.Classes.ClassID_1;
using AssetRipper.SourceGenerated.Classes.ClassID_114;
using AssetRipper.SourceGenerated.Classes.ClassID_2;
using AssetRipper.SourceGenerated.Classes.ClassID_223;
using AssetRipper.SourceGenerated.Classes.ClassID_25;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using AssetRipper.SourceGenerated.Extensions;

namespace AssetRipper.Export.Modules.Models.Viewing;

/// <summary>
/// All objects of a scene in the order that gives them their numbers: parents before their children, and children in the order of the game.
/// </summary>
/// <remarks>
/// The place of an object in each of the lists is its number.
/// </remarks>
internal sealed class SceneWalk
{
	private readonly List<IGameObject> objects = [];
	private readonly List<ITransform> transforms = [];
	private readonly List<int> parents = [];
	private readonly List<ViewerObjectFlags> flags = [];
	private readonly List<ScenePlace> places = [];
	private readonly List<IComponent[]> components = [];
	private readonly Dictionary<ITransform, int> numbers = new(ReferenceEqualityComparer.Instance);

	/// <summary>
	/// Goes through a scene.
	/// </summary>
	/// <remarks>
	/// A damaged file can have thousands of levels, or name an object as the child of two others. So this has its own stack, and an
	/// object only comes where it is found first.
	/// </remarks>
	/// <param name="roots">The objects at the top.</param>
	public SceneWalk(IEnumerable<ITransform> roots)
	{
		Stack<(ITransform Transform, int Parent)> stack = new(roots.Reverse().Select(root => (root, -1)));
		while (stack.TryPop(out (ITransform Transform, int Parent) next))
		{
			if (next.Transform.GameObject_C4P is not { } gameObject || !numbers.TryAdd(next.Transform, objects.Count))
			{
				continue;
			}
			int index = objects.Count;
			Add(gameObject, next.Transform, next.Parent);
			foreach (ITransform child in next.Transform.Children_C4P.WhereNotNull().Reverse())
			{
				stack.Push((child, index));
			}
		}
	}

	/// <summary>
	/// The number of objects.
	/// </summary>
	public int Count => objects.Count;

	/// <summary>
	/// The objects.
	/// </summary>
	public IReadOnlyList<IGameObject> Objects => objects;

	/// <summary>
	/// The Transform of each object.
	/// </summary>
	public IReadOnlyList<ITransform> Transforms => transforms;

	/// <summary>
	/// The number of the parent of each object, or -1.
	/// </summary>
	public IReadOnlyList<int> Parents => parents;

	/// <summary>
	/// What the browser knows about each object.
	/// </summary>
	public IReadOnlyList<ViewerObjectFlags> Flags => flags;

	/// <summary>
	/// The place of each object.
	/// </summary>
	public IReadOnlyList<ScenePlace> Places => places;

	/// <summary>
	/// The components of each object that exist, in the order of the game.
	/// </summary>
	public IReadOnlyList<IComponent[]> Components => components;

	/// <summary>
	/// Finds the number of an object.
	/// </summary>
	/// <returns>The number, or -1 when the object is not in this scene.</returns>
	public int IndexOf(ITransform? transform)
	{
		return transform is not null && numbers.TryGetValue(transform, out int index) ? index : -1;
	}

	/// <summary>
	/// Whether an object and all its parents are on.
	/// </summary>
	public bool IsActive(int index)
	{
		return (flags[index] & ViewerObjectFlags.ActiveInHierarchy) != 0;
	}

	/// <summary>
	/// Whether an object belongs to a canvas that covers the screen. The viewer does not draw these.
	/// </summary>
	public bool IsOnScreen(int index)
	{
		return places[index].Canvas is CanvasKind.Screen;
	}

	private void Add(IGameObject gameObject, ITransform transform, int parent)
	{
		IComponent[] found = gameObject.GetComponentAccessList().WhereNotNull().ToArray();
		ScenePlace place = (parent < 0 ? ScenePlace.Top : places[parent]).GetChild(transform, found.OfType<ICanvas>().FirstOrDefault());

		ViewerObjectFlags flag = place.Canvas is CanvasKind.Screen ? ViewerObjectFlags.ScreenCanvas : ViewerObjectFlags.None;
		if (gameObject.GetIsActive())
		{
			flag |= ViewerObjectFlags.Active;
			if (parent < 0 || IsActive(parent))
			{
				flag |= ViewerObjectFlags.ActiveInHierarchy;
			}
		}
		foreach (IComponent component in found)
		{
			flag |= component switch
			{
				IRenderer => ViewerObjectFlags.Renderer,
				IMonoBehaviour => ViewerObjectFlags.Script,
				_ => ViewerObjectFlags.None,
			};
		}

		objects.Add(gameObject);
		transforms.Add(transform);
		parents.Add(parent);
		flags.Add(flag);
		places.Add(place);
		components.Add(found);
	}
}
