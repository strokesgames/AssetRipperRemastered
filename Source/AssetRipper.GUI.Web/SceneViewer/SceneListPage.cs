using AssetRipper.Assets;
using AssetRipper.GUI.Web.Paths;
using AssetRipper.Processing.Prefabs;
using AssetRipper.SourceGenerated.Classes.ClassID_1;
using AssetRipper.Web.Content;
using System.Globalization;

namespace AssetRipper.GUI.Web.SceneViewer;

/// <summary>
/// The scenes and prefabs of a game with their number of objects, and links into the viewer.
/// </summary>
/// <remarks>
/// Prefabs matter as much as scenes, because many games build their levels from them while they run.
/// </remarks>
/// <param name="game">The game.</param>
internal sealed class SceneListPage(ViewerGame game) : DefaultPage
{
	/// <summary>
	/// Large games have more than ten thousand prefabs, and most of them are a single object.
	/// </summary>
	internal const int MaxPrefabs = 1000;

	/// <summary>
	/// The script of the filter box.
	/// </summary>
	public const string ScriptUrl = "/js/scene_viewer_list.js";

	/// <inheritdoc/>
	public override string GetTitle()
	{
		return Localization.SceneViewerTitle;
	}

	/// <inheritdoc/>
	public override void WriteInnerContent(TextWriter writer)
	{
		List<Row> scenes = [.. game.Bundle.Scenes.Select(static scene => new Row(scene.Name, SceneViewerLink.GetUrl(scene), scene.Assets.OfType<IGameObject>().Count()))];
		List<PrefabHierarchyObject> prefabs = [.. game.Bundle.FetchAssets().OfType<PrefabHierarchyObject>()];

		new H1(writer).Close(GetTitle());
		new Input(writer).WithId("sv-filter").WithClass("form-control my-3").WithType("search").WithAutocomplete("off")
			.WithPlaceholder(Localization.SceneViewerFilter.ToHtml())
			.WithCustomAttribute("aria-label", Localization.SceneViewerFilter.ToHtml())
			.Close();
		WriteList(writer, Localization.SceneViewerScenes, scenes);
		WriteList(writer, Localization.SceneViewerPrefabs, prefabs
			.OrderByDescending(static prefab => prefab.GameObjects.Count)
			.ThenBy(static prefab => prefab.Name.String, StringComparer.Ordinal)
			.Take(MaxPrefabs)
			.Select(static prefab => new Row(prefab.Name, SceneViewerLink.GetUrl(prefab.Root.GetPath()), prefab.GameObjects.Count)));
		if (prefabs.Count > MaxPrefabs)
		{
			new P(writer).Close(Localization.SceneViewerPrefabsCut.Replace("{0}", MaxPrefabs.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal));
		}
	}

	/// <inheritdoc/>
	protected override void WriteScriptReferences(TextWriter writer)
	{
		base.WriteScriptReferences(writer);
		new Script(writer).WithType("module").WithSrc(ScriptUrl).Close();
	}

	private static void WriteList(TextWriter writer, string title, IEnumerable<Row> rows)
	{
		using (new Table(writer).WithClass("table sv-list").End())
		{
			using (new Thead(writer).End())
			{
				using (new Tr(writer).End())
				{
					new Th(writer).Close(title);
					new Th(writer).WithClass("text-end").Close(Localization.SceneViewerObjects);
				}
			}
			using (new Tbody(writer).End())
			{
				foreach (Row row in rows)
				{
					using (new Tr(writer).End())
					{
						using (new Td(writer).End())
						{
							SceneViewerLink.Write(writer, row.Url, string.IsNullOrWhiteSpace(row.Name) ? Localization.SceneViewerUnnamed : row.Name, "text-break");
						}
						new Td(writer).WithClass("text-end").Close(row.Objects.ToString(CultureInfo.InvariantCulture));
					}
				}
			}
		}
	}

	/// <param name="Name">The name for people.</param>
	/// <param name="Url">The address in the viewer.</param>
	/// <param name="Objects">How many objects it has.</param>
	private readonly record struct Row(string Name, string Url, int Objects);
}
