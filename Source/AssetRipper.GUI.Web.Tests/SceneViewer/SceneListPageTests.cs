using AssetRipper.GUI.Localizations;
using AssetRipper.GUI.Web.Paths;
using AssetRipper.GUI.Web.SceneViewer;
using AssetRipper.Processing.Prefabs;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using AssetRipper.SourceGenerated.Extensions;
using System.Net;
using System.Text.RegularExpressions;

namespace AssetRipper.GUI.Web.Tests.SceneViewer;

/// <summary>
/// The page with the scenes and prefabs of a game.
/// </summary>
internal partial class SceneListPageTests
{
	private const string HostileName = "\"><script>x</script>";

	[Test]
	public async Task ScenesAndPrefabsHaveTheirNumberOfObjects()
	{
		ViewerTestGame game = new("Level");
		ITransform house = game.AddToScene("House");
		game.AddToScene("Door", house);
		game.AddToScene("Lamp");
		AddPrefab(game, "Chair", 2);

		string html = new SceneListPage(game.Viewer).ToString();

		await Assert.That(string.Join(", ", GetRows(html))).IsEqualTo("Level: 3, Chair: 2");
	}

	[Test]
	public async Task LargePrefabsComeFirst()
	{
		ViewerTestGame game = new("Level");
		AddPrefab(game, "Cup", 1);
		AddPrefab(game, "Ship", 5);
		AddPrefab(game, "Box", 1);

		string html = new SceneListPage(game.Viewer).ToString();

		await Assert.That(string.Join(", ", GetRows(html))).IsEqualTo("Level: 0, Ship: 5, Box: 1, Cup: 1");
	}

	[Test]
	public async Task PrefabOpensWithItsRoot()
	{
		ViewerTestGame game = new();
		ITransform chair = AddPrefab(game, "Chair", 3);

		string html = new SceneListPage(game.Viewer).ToString();

		string path = chair.GameObject_C4P!.GetPath().ToJson();
		await Assert.That(html).Contains($"href=\"/SceneViewer/View?Root={WebUtility.UrlEncode(path)}\"");
	}

	[Test]
	public async Task NamesAreOnlyText()
	{
		ViewerTestGame game = new(HostileName);
		AddPrefab(game, HostileName, 1);
		AddPrefab(game, " ", 1);

		string html = new SceneListPage(game.Viewer).ToString();

		using (Assert.Multiple())
		{
			await Assert.That(html).DoesNotContain("<script>x");
			await Assert.That(string.Join(", ", GetRows(html))).IsEqualTo($"{HostileName}: 0, {Localization.SceneViewerUnnamed}: 1, {HostileName}: 1");
		}
	}

	[Test]
	[Arguments(SceneListPage.MaxPrefabs, false)]
	[Arguments(SceneListPage.MaxPrefabs + 1, true)]
	public async Task OnlyTheLargestPrefabsAreListed(int count, bool isCut)
	{
		ViewerTestGame game = new();
		for (int i = 0; i < count; i++)
		{
			AddPrefab(game, $"Cup {i}", 1);
		}

		string html = new SceneListPage(game.Viewer).ToString();

		using (Assert.Multiple())
		{
			await Assert.That(GetRows(html).Length).IsEqualTo(1 + SceneListPage.MaxPrefabs);
			await Assert.That(html.Contains(Localization.SceneViewerPrefabsCut.Replace("{0}", "1000", StringComparison.Ordinal), StringComparison.Ordinal)).IsEqualTo(isCut);
		}
	}

	[Test]
	public async Task FilterHasItsScript()
	{
		string html = new SceneListPage(new ViewerTestGame().Viewer).ToString();

		using (Assert.Multiple())
		{
			await Assert.That(html).Contains("id=\"sv-filter\"");
			await Assert.That(html).Contains($"<script type=\"module\" src=\"{SceneListPage.ScriptUrl}\"></script>");
			await Assert.That(SceneViewerEndpoints.ScriptUrls).Contains(SceneListPage.ScriptUrl);
		}
	}

	private static ITransform AddPrefab(ViewerTestGame game, string name, int objects)
	{
		ITransform root = game.AddPrefab(name);
		for (int i = 1; i < objects; i++)
		{
			game.AddPrefab($"{name} part {i}", root);
		}
		PrefabHierarchyObject.Create(game.Assets, root.GameObject_C4P!, game.Assets.CreatePrefabInstance());
		return root;
	}

	private static string[] GetRows(string html)
	{
		return [.. TableRow().Matches(html).Select(match => $"{WebUtility.HtmlDecode(match.Groups[1].Value)}: {match.Groups[2].Value}")];
	}

	[GeneratedRegex(@"<tr><td><a [^>]*>([^<]*)</a></td><td[^>]*>(\d+)</td></tr>")]
	private static partial Regex TableRow();
}
