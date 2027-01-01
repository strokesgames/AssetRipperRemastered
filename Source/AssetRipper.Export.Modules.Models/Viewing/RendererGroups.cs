using AssetRipper.Export.Modules.Models.Characters.Skins;
using AssetRipper.Export.Modules.Models.Viewing.Texts;
using AssetRipper.SourceGenerated.Classes.ClassID_205;
using AssetRipper.SourceGenerated.Classes.ClassID_212;
using AssetRipper.SourceGenerated.Classes.ClassID_25;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using AssetRipper.SourceGenerated.Extensions;
using System.Numerics;

namespace AssetRipper.Export.Modules.Models.Viewing;

/// <summary>
/// Puts the renderers of a scene together that have the same mesh and the same look.
/// </summary>
/// <remarks>
/// Renderers that the game does not show are in here as well, because the viewer shows them while they are selected.
/// </remarks>
internal sealed class RendererGroups
{
	private readonly SceneWalk walk;
	private readonly IReadOnlyList<int> lightmaps;
	private readonly NumberedList<GeometrySource> meshes = new();
	private readonly List<RendererGroup> groups = [];
	private readonly HashSet<IRenderer> lowerDetails;

	/// <param name="walk">The objects of the scene.</param>
	/// <param name="drawables">The renderers that can be drawn.</param>
	/// <param name="lightmaps">The number of the texture for each light map of the scene, or -1.</param>
	/// <param name="texts">The texts that can be drawn.</param>
	public RendererGroups(SceneWalk walk, IReadOnlyList<Drawable> drawables, IReadOnlyList<int> lightmaps, IReadOnlyList<TextDrawable> texts)
	{
		this.walk = walk;
		this.lightmaps = lightmaps;

		Drawable = drawables.Select(static drawable => drawable.Renderer).Concat(texts.Select(static text => text.Renderer).OfType<IRenderer>()).ToHashSet();
		// Only these can be a version that hides the others, see DetailLevels.
		HashSet<IRenderer> withGeometry = Drawable.Where(static renderer => !renderer.OnlyCastsShadows()).ToHashSet();
		ITransform[] transforms = GetTransformsWithDetailLevels(walk).ToArray();
		lowerDetails = DetailLevels.FindLower(transforms, withGeometry.Contains);
		lowerDetails.UnionWith(DetailLevels.FindLowerOfHidden(transforms, withGeometry.Contains));

		AddMeshes(drawables.Where(static drawable => drawable.Renderer is not ISpriteRenderer));
		AddFlat(drawables.Where(static drawable => drawable.Renderer is ISpriteRenderer).ToArray(), texts);

		(int Object, IRenderer Renderer)[] renderers = Enumerable.Range(0, walk.Count).SelectMany(i => walk.Components[i].OfType<IRenderer>().Select(renderer => (i, renderer))).ToArray();
		Count = renderers.Length;
		ShownCount = renderers.Count(pair => IsShown(pair.Object, pair.Renderer));
	}

	/// <summary>
	/// The meshes. Their place is their number.
	/// </summary>
	public IReadOnlyList<GeometrySource> Meshes => meshes.Items;

	/// <summary>
	/// The groups: first the ordinary objects, then the sprites and texts in the order in which they are drawn.
	/// </summary>
	public IReadOnlyList<RendererGroup> Groups => groups;

	/// <summary>
	/// The order of the sprites and texts that stand between the ordinary objects, because they have no layer or order of their own. What has
	/// a smaller number is behind everything clear, and what has a larger one is in front of it. This is 0 when all of them are in front.
	/// </summary>
	public int MiddleOrder { get; private set; }

	/// <summary>
	/// The renderers that the browser can draw, whether the game shows them or not.
	/// </summary>
	public IReadOnlySet<IRenderer> Drawable { get; }

	/// <summary>
	/// Renderers with a more detailed one at the same place. They are not shown, also when their object is on.
	/// </summary>
	public IReadOnlySet<IRenderer> LowerDetails => lowerDetails;

	/// <summary>
	/// The number of all renderers in the scene, also of those that the viewer cannot draw.
	/// </summary>
	public int Count { get; }

	/// <summary>
	/// The number of all renderers that the game shows, also of those that the viewer cannot draw.
	/// </summary>
	public int ShownCount { get; }

	/// <summary>
	/// Whether the game shows a renderer.
	/// </summary>
	/// <param name="index">The number of its object.</param>
	/// <param name="renderer">The renderer.</param>
	public bool IsShown(int index, IRenderer renderer)
	{
		return renderer.Enabled_C25 && walk.IsActive(index) && GetFlags(renderer) is ViewerInstanceFlags.None;
	}

	private ViewerInstanceFlags GetFlags(IRenderer renderer)
	{
		return (lowerDetails.Contains(renderer) ? ViewerInstanceFlags.LowerDetail : ViewerInstanceFlags.None)
			| (renderer.OnlyCastsShadows() ? ViewerInstanceFlags.OnlyShadow : ViewerInstanceFlags.None);
	}

	/// <summary>
	/// The materials in the picture, each one once.
	/// </summary>
	public IEnumerable<int> GetShownMaterials()
	{
		return groups
			.Where(static group => group.ShownCount > 0)
			.SelectMany(static group => group.Look.Parts.Items)
			.Select(static part => part.Material)
			.Where(static material => material >= 0)
			.Distinct();
	}

	/// <summary>
	/// The layers of everything that can be drawn, one bit for each. All of them when there is nothing.
	/// </summary>
	public uint GetLayers()
	{
		uint layers = groups
			.SelectMany(static group => group.Instances)
			.Aggregate(0u, (layers, instance) => layers | 1u << (int)(walk.Objects[instance.Object].Layer % 32));
		return layers == 0 ? uint.MaxValue : layers;
	}

	private static IEnumerable<ITransform> GetTransformsWithDetailLevels(SceneWalk walk)
	{
		return Enumerable.Range(0, walk.Count)
			.Where(i => walk.Components[i].Any(static component => component is ILODGroup))
			.Select(i => walk.Transforms[i]);
	}

	private void AddMeshes(IEnumerable<Drawable> drawables)
	{
		// The groups stay in the order in which they come first.
		foreach (IGrouping<RendererLook, Drawable> group in drawables.GroupBy(GetLook))
		{
			groups.Add(RendererGroup.Create(group.Key, 0, group.Select(drawable => CreateInstance(drawable, Vector4.One))));
		}
	}

	/// <summary>
	/// Adds the sprites and texts. Each one covers the ones before it, so only neighbors can be drawn together.
	/// </summary>
	/// <remarks>
	/// When most things are no sprites, the camera can be anywhere. What has the same layer and order then covers what is farther away from it, so
	/// all of these have the same number and the page decides.
	/// </remarks>
	private void AddFlat(IReadOnlyList<Drawable> sprites, IReadOnlyList<TextDrawable> texts)
	{
		if (sprites.Count == 0 && texts.All(static text => (text.SortingLayer, text.SortingOrder) == (0, 0)))
		{
			groups.AddRange(texts.Select(text => CreateGroup(text, 0)));
			return;
		}
		IEnumerable<FlatItem> sorted = sprites.Select(static sprite => new FlatItem(sprite.Object, sprite.Renderer.SortingLayer_C25, sprite.Renderer.SortingOrder_C25, sprite, null))
			.Concat(texts.Select(static text => new FlatItem(text.Text.Object, text.SortingLayer, text.SortingOrder, null, text)))
			.OrderBy(static item => item.Layer)
			.ThenBy(static item => item.Order)
			.ThenByDescending(item => walk.Places[item.Object].World.Translation.Z)
			.ThenBy(static item => item.Object);

		bool isFlat = sprites.Count(sprite => IsShown(sprite.Object, sprite.Renderer)) > groups.Sum(static group => group.ShownCount);
		int order = 0;
		(int Layer, int Order)? last = null;
		RendererLook look = default;
		List<RendererInstance> neighbors = [];
		foreach (FlatItem item in sorted)
		{
			if (!isFlat)
			{
				(int Layer, int Order) place = (item.Layer, item.Order);
				if (MiddleOrder == 0 && place.CompareTo((0, 0)) >= 0)
				{
					MiddleOrder = ++order;
					last = (0, 0);
				}
				order += last == place ? 0 : 1;
				last = place;
				groups.Add(item.Text is not null
					? CreateGroup(item.Text, order)
					: RendererGroup.Create(GetLook(item.Sprite!), order, [CreateInstance(item.Sprite!, GetColor((ISpriteRenderer)item.Sprite!.Renderer))]));
				continue;
			}
			if (item.Text is { } text)
			{
				if (neighbors.Count > 0)
				{
					AddNeighbors();
				}
				groups.Add(CreateGroup(text, ++order));
				continue;
			}
			Drawable drawable = item.Sprite!;
			RendererLook next = GetLook(drawable);
			if (neighbors.Count > 0 && next != look)
			{
				AddNeighbors();
			}
			look = next;
			neighbors.Add(CreateInstance(drawable, GetColor((ISpriteRenderer)drawable.Renderer)));
		}
		if (neighbors.Count > 0)
		{
			AddNeighbors();
		}
		if (!isFlat && MiddleOrder == 0)
		{
			MiddleOrder = order + 1;
		}

		void AddNeighbors()
		{
			order++;
			groups.Add(RendererGroup.Create(look, order, neighbors));
			neighbors.Clear();
		}
	}

	/// <summary>
	/// Makes the group of a text. No other renderer has the same mesh.
	/// </summary>
	private RendererGroup CreateGroup(TextDrawable text, int order)
	{
		int index = text.Text.Object;
		RendererLook look = new(meshes.GetNumber(text.Geometry), text.Parts, -1, walk.Places[index].World.GetDeterminant() < 0);
		RendererInstance instance = new(
			index,
			index,
			text.Text.IsShown && (text.Renderer is null || IsShown(index, text.Renderer)),
			new Vector4(1, 1, 0, 0),
			new Vector4(1, 1, 1, text.Alpha),
			text.Renderer is null ? ViewerInstanceFlags.None : GetFlags(text.Renderer));
		return RendererGroup.Create(look, order, [instance]);
	}

	private RendererLook GetLook(Drawable drawable)
	{
		int lightmap = drawable.Renderer.GetLightmapIndex();
		bool hasLightmap = lightmap < lightmaps.Count && lightmaps[lightmap] >= 0;
		return new RendererLook(meshes.GetNumber(drawable.Source), drawable.Parts, hasLightmap ? lightmap : -1, drawable.IsMirrored);
	}

	private RendererInstance CreateInstance(Drawable drawable, Vector4 color)
	{
		return new RendererInstance(drawable.Object, drawable.MatrixObject, IsShown(drawable.Object, drawable.Renderer), drawable.LightmapPlace, color, GetFlags(drawable.Renderer));
	}

	private static Vector4 GetColor(ISpriteRenderer renderer)
	{
		return new(renderer.Color.R, renderer.Color.G, renderer.Color.B, renderer.Color.A);
	}

	/// <summary>
	/// A sprite or a text with what decides about the order.
	/// </summary>
	private readonly record struct FlatItem(int Object, int Layer, int Order, Drawable? Sprite, TextDrawable? Text);
}
