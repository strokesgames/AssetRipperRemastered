using AssetRipper.Export.Modules.Models.Viewing.Texts;
using AssetRipper.SourceGenerated;
using AssetRipper.SourceGenerated.Classes.ClassID_102;
using AssetRipper.SourceGenerated.Classes.ClassID_114;
using AssetRipper.SourceGenerated.Classes.ClassID_115;
using AssetRipper.SourceGenerated.Classes.ClassID_137;
using AssetRipper.SourceGenerated.Classes.ClassID_2;
using AssetRipper.SourceGenerated.Classes.ClassID_212;
using AssetRipper.SourceGenerated.Classes.ClassID_218;
using AssetRipper.SourceGenerated.Classes.ClassID_223;
using AssetRipper.SourceGenerated.Classes.ClassID_23;
using AssetRipper.SourceGenerated.Classes.ClassID_25;
using AssetRipper.SourceGenerated.Classes.ClassID_33;
using AssetRipper.SourceGenerated.Classes.ClassID_331;
using AssetRipper.SourceGenerated.Classes.ClassID_43;
using AssetRipper.SourceGenerated.Extensions;

namespace AssetRipper.Export.Modules.Models.Viewing;

/// <summary>
/// Things of one kind that the game shows and the viewer does not.
/// </summary>
/// <param name="Kind">The name of the kind in the format.</param>
/// <param name="Objects">The numbers of the objects.</param>
internal sealed record class MissingPart(string Kind, IReadOnlyList<int> Objects)
{
	/// <summary>
	/// The name of the reason for each object, or nothing when all of this kind are missing for the same one, which needs no word.
	/// </summary>
	public IReadOnlyList<string> Reasons { get; init; } = [];
}

/// <summary>
/// Finds what is missing in the picture, so that the page can say it.
/// </summary>
internal static class MissingParts
{
	private const string Terrain = "terrain";
	private const string Tilemap = "tilemap";
	private const string Canvas = "canvas";
	private const string Text = "text";
	private const string Particles = "particles";
	private const string Line = "line";
	private const string Mask = "mask";
	private const string Other = "other";

	private static readonly string[] Kinds = [Terrain, Tilemap, Canvas, Text, Particles, Line, Mask, Other];

	/// <summary>
	/// Goes through all objects that the game shows.
	/// </summary>
	/// <param name="walk">The objects of the scene.</param>
	/// <param name="groups">What is in the picture.</param>
	/// <param name="texts">The texts, also the ones that are in the picture.</param>
	/// <returns>The kinds that are there.</returns>
	public static IReadOnlyList<MissingPart> Find(SceneWalk walk, RendererGroups groups, IReadOnlyList<ViewerText> texts)
	{
		ILookup<string, int> objects = Enumerable.Range(0, walk.Count)
			.Where(walk.IsActive)
			.SelectMany(i => GetKinds(walk, groups, i).Distinct().Select(kind => (Kind: kind, Object: i)))
			.ToLookup(static pair => pair.Kind, static pair => pair.Object);
		MissingPart missingTexts = FindTexts(texts);
		return Kinds
			.Select(kind => kind == Text ? missingTexts : new MissingPart(kind, objects[kind].ToArray()))
			.Where(static part => part.Objects.Count > 0)
			.ToArray();
	}

	private static MissingPart FindTexts(IReadOnlyList<ViewerText> texts)
	{
		ViewerText[] missing = texts
			.Where(static text => text.IsShown && text.Problem is not TextProblem.None)
			.DistinctBy(static text => text.Object)
			.ToArray();
		return new MissingPart(Text, missing.Select(static text => text.Object).ToArray())
		{
			Reasons = missing.Select(static text => TextProblems.GetName(text.Problem)!).ToArray(),
		};
	}

	/// <summary>
	/// Gets the words for a kind in a sentence.
	/// </summary>
	/// <param name="kind">The name of the kind in the format.</param>
	public static string GetDescription(string kind)
	{
		return kind switch
		{
			Tilemap => "tilemaps",
			Canvas => "user interfaces",
			Text => "texts",
			Line => "lines and trails",
			Mask => "sprite masks",
			Other => "other things that are made of lines, points or billboards",
			_ => kind,
		};
	}

	private static IEnumerable<string> GetKinds(SceneWalk walk, RendererGroups groups, int index)
	{
		foreach (IComponent component in walk.Components[index])
		{
			string? kind = component switch
			{
				ITerrain { Enabled: not 0 } => Terrain,
				ICanvas { Enabled: not 0 } when IsTopCanvas(walk, index) => Canvas,
				// A canvas on the screen counts as a whole.
				IRenderer renderer when !walk.IsOnScreen(index) && groups.IsShown(index, renderer) && !groups.Drawable.Contains(renderer) => GetKind(renderer, walk.Components[index]),
				_ => null,
			};
			if (kind is not null)
			{
				yield return kind;
			}
		}
	}

	private static string? GetKind(IRenderer renderer, IComponent[] components)
	{
		return (ClassIDType)renderer.ClassID switch
		{
			ClassIDType.TilemapRenderer => Tilemap,
			ClassIDType.ParticleSystemRenderer or ClassIDType.ParticleRenderer or ClassIDType.VFXRenderer => Particles,
			ClassIDType.LineRenderer or ClassIDType.TrailRenderer => Line,
			_ => renderer switch
			{
				ISpriteMask => Mask,
				// A sprite that is not drawn has no picture or no size.
				ISpriteRenderer => null,
				// These are in the list of texts, with the reason.
				IMeshRenderer when components.Any(IsText) => null,
				IMeshRenderer => HasOnlyLines(renderer, components.OfType<IMeshFilter>().FirstOrDefault()?.MeshP) ? Other : null,
				ISkinnedMeshRenderer skinned => HasOnlyLines(renderer, skinned.MeshP) ? Other : null,
				_ => Other,
			},
		};
	}

	/// <summary>
	/// Whether the game shows a mesh that has no triangles, but lines or points.
	/// </summary>
	private static bool HasOnlyLines(IRenderer renderer, IMesh? mesh)
	{
		return mesh is not null
			&& renderer.Materials_C25P.Any(MaterialReader.IsVisible)
			&& mesh.SubMeshes.Any(static subMesh => subMesh.IndexCount > 0)
			&& !mesh.SubMeshes.Any(DrawableFinder.HasTriangles);
	}

	/// <summary>
	/// Whether a component makes the mesh of a text while the game runs.
	/// </summary>
	private static bool IsText(IComponent component)
	{
		return component is ITextMesh
			|| component is IMonoBehaviour monoBehaviour && monoBehaviour.TryGetScript(out IMonoScript? script) && script.IsType("TMPro", "TextMeshPro");
	}

	private static bool IsTopCanvas(SceneWalk walk, int index)
	{
		int parent = walk.Parents[index];
		return parent < 0 || walk.Places[parent].Canvas is CanvasKind.None;
	}
}
