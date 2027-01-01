using AssetRipper.Export.Modules.Models.Characters.Skins;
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
	public RendererGroups(SceneWalk walk, IReadOnlyList<Drawable> drawables, IReadOnlyList<int> lightmaps)
	{
		this.walk = walk;
		this.lightmaps = lightmaps;

		Drawable = drawables.Select(static drawable => drawable.Renderer).ToHashSet();
		// Only these can be a version that hides the others, see DetailLevels.
		HashSet<IRenderer> withGeometry = Drawable.Where(static renderer => !renderer.OnlyCastsShadows()).ToHashSet();
		ITransform[] transforms = GetTransformsWithDetailLevels(walk).ToArray();
		lowerDetails = DetailLevels.FindLower(transforms, withGeometry.Contains);
		lowerDetails.UnionWith(DetailLevels.FindLowerOfHidden(transforms, withGeometry.Contains));

		AddMeshes(drawables.Where(static drawable => drawable.Renderer is not ISpriteRenderer));
		AddSprites(drawables.Where(static drawable => drawable.Renderer is ISpriteRenderer));

		(int Object, IRenderer Renderer)[] renderers = Enumerable.Range(0, walk.Count).SelectMany(i => walk.Components[i].OfType<IRenderer>().Select(renderer => (i, renderer))).ToArray();
		Count = renderers.Length;
		ShownCount = renderers.Count(pair => IsShown(pair.Object, pair.Renderer));
	}

	/// <summary>
	/// The meshes. Their place is their number.
	/// </summary>
	public IReadOnlyList<GeometrySource> Meshes => meshes.Items;

	/// <summary>
	/// The groups: first the ordinary objects, then the sprites in the order in which they are drawn.
	/// </summary>
	public IReadOnlyList<RendererGroup> Groups => groups;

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
	/// Adds the sprites. Each one covers the ones before it, so only neighbors can be drawn together.
	/// </summary>
	private void AddSprites(IEnumerable<Drawable> drawables)
	{
		IEnumerable<Drawable> sorted = drawables
			.OrderBy(static drawable => drawable.Renderer.SortingLayer_C25)
			.ThenBy(static drawable => drawable.Renderer.SortingOrder_C25)
			.ThenByDescending(drawable => walk.Places[drawable.Object].World.Translation.Z)
			.ThenBy(static drawable => drawable.Object);

		int order = 0;
		RendererLook look = default;
		List<RendererInstance> neighbors = [];
		foreach (Drawable drawable in sorted)
		{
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

		void AddNeighbors()
		{
			order++;
			groups.Add(RendererGroup.Create(look, order, neighbors));
			neighbors.Clear();
		}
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
}
