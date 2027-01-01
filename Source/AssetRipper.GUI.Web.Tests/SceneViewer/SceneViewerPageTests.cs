using AssetRipper.GUI.Localizations;
using AssetRipper.GUI.Web.Pages.Scenes;
using AssetRipper.GUI.Web.Paths;
using AssetRipper.GUI.Web.SceneViewer;
using AssetRipper.Processing.Prefabs;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using System.Net;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AssetRipper.GUI.Web.Tests.SceneViewer;

/// <summary>
/// The HTML of the viewer. Names in a game can be anything, also HTML.
/// </summary>
internal partial class SceneViewerPageTests
{
	private const string HostileName = "\"><script>x</script>";

	[Test]
	public async Task HostileNameIsOnlyText()
	{
		ViewerTestGame game = new(HostileName);
		ITransform prefab = game.AddPrefab(HostileName);

		foreach ((string address, SceneViewerEndpoints.Handler handler, (string, string)[] parameters) in ((string, SceneViewerEndpoints.Handler, (string, string)[])[])
		[
			("scene", SceneViewerEndpoints.WriteViewAsync, [("Path", ((ScenePath)game.SceneAssets.GetPath()).ToJson()), ("Select", prefab.GetPath().ToJson())]),
			("prefab", SceneViewerEndpoints.WriteViewAsync, [("Root", prefab.GameObject_C4P!.GetPath().ToJson())]),
			("list", SceneViewerEndpoints.WriteListAsync, []),
		])
		{
			ViewerAnswer answer = await ViewerAnswer.AskAsync(game.GameData, handler, parameters);

			using (Assert.Multiple())
			{
				await Assert.That(answer.StatusCode).IsEqualTo(200).Because(address);
				await Assert.That(answer.Response.ContentType).IsEqualTo("text/html").Because(address);
				await Assert.That(answer.Text).Contains(WebUtility.HtmlEncode(HostileName)).Because(address);
				await Assert.That(answer.Text).DoesNotContain("<script>x").Because(address);
				await Assert.That(answer.Text).DoesNotContain("\">&lt;script").Because(address);
			}
		}
	}

	[Test]
	public async Task PageOnlyAllowsFilesOfTheProgram()
	{
		ViewerTestGame game = new();

		ViewerAnswer answer = await ViewerAnswer.AskAsync(game.GameData, SceneViewerEndpoints.WriteViewAsync, ("Path", ((ScenePath)game.SceneAssets.GetPath()).ToJson()));

		using (Assert.Multiple())
		{
			await Assert.That(answer.Response.Headers.ContentSecurityPolicy.ToString()).IsEqualTo("default-src 'none'; script-src 'self'; style-src 'self'; img-src 'self' data:; connect-src 'self'; base-uri 'none'; form-action 'none'; frame-ancestors 'none'");
			await Assert.That(answer.Response.Headers.XContentTypeOptions.ToString()).IsEqualTo("nosniff");
			await Assert.That(ScriptTag().Matches(answer.Text).Select(match => match.Value)).IsEquivalentTo((string[])["<script type=\"module\" src=\"/js/scene_viewer_main.js\"></script>"]);
			await Assert.That(InlineCode().Matches(answer.Text).Select(match => match.Value)).IsEmpty();
		}
	}

	[Test]
	public async Task PageHasEveryPlaceThatTheScriptsFill()
	{
		string html = new SceneViewerPage("Level", "Path=x", "").ToString();

		foreach (string id in (string[])["top", "back", "title", "mode", "light", "fog", "colors", "help", "left", "search", "tree", "view", "canvas", "message", "code", "panel", "status"])
		{
			await Assert.That(html).Contains($"id=\"sv-{id}\"");
		}
		await Assert.That(html).Contains("data-query=\"Path=x\"").And.Contains("data-select=\"\"").And.Contains("data-bs-theme=\"dark\"");
	}

	[Test]
	public async Task PageHasEveryTextOfTheViewer()
	{
		string html = new SceneViewerPage("Level", "", "").ToString();
		using JsonDocument texts = JsonDocument.Parse(WebUtility.HtmlDecode(DataTexts().Match(html).Groups[1].Value));

		string[] onPage = [.. texts.RootElement.EnumerateObject().Select(text => $"{ToPascalCase(text.Name)}: {text.Value.GetString()}")];
		string[] translated = [.. typeof(Localization).GetProperties(BindingFlags.Public | BindingFlags.Static)
			.Where(property => property.Name.StartsWith("SceneViewer", StringComparison.Ordinal))
			.Select(property => $"{property.Name}: {property.GetValue(null)}")];
		using (Assert.Multiple())
		{
			await Assert.That(onPage.Length).IsEqualTo(83);
			await Assert.That(onPage).IsEquivalentTo(translated);
		}
	}

	[Test]
	public async Task ScenePageLinksToTheViewer()
	{
		ViewerTestGame game = new();
		ViewPage page = new() { Scene = game.Scene, Path = (ScenePath)game.SceneAssets.GetPath() };

		string html = page.ToString();

		await Assert.That(html).Contains($"href=\"/SceneViewer/View?Path={WebUtility.UrlEncode(page.Path.ToJson())}\">{Localization.SceneViewerOpen}</a>");
	}

	[Test]
	public async Task ObjectsAndTheirComponentsLinkToTheViewer()
	{
		ViewerTestGame game = new();
		ITransform door = game.AddToScene("Door");
		door.MainAsset = SceneHierarchyObject.Create(game.Assets, game.Scene);
		ITransform chair = game.AddPrefab("Chair");

		bool hasDoor = SceneViewerLink.TryGetUrl(door, door.GetPath(), out string? doorUrl);
		bool hasChair = SceneViewerLink.TryGetUrl(chair.GameObject_C4P!, chair.GameObject_C4P!.GetPath(), out string? chairUrl);
		bool hasScene = SceneViewerLink.TryGetUrl(door.MainAsset, door.MainAsset.GetPath(), out _);

		using (Assert.Multiple())
		{
			await Assert.That(hasDoor && hasChair).IsTrue();
			await Assert.That(doorUrl).StartsWith("/SceneViewer/View?Path=").And.EndsWith($"&Select={WebUtility.UrlEncode(door.GetPath().ToJson())}");
			await Assert.That(chairUrl).StartsWith("/SceneViewer/View?Root=").And.EndsWith($"&Select={WebUtility.UrlEncode(chair.GameObject_C4P!.GetPath().ToJson())}");
			await Assert.That(hasScene).IsFalse().Because("it is not an object that can be selected");
		}
	}

	private static string ToPascalCase(string key)
	{
		return $"SceneViewer{string.Concat(key.Split('_').Select(word => $"{char.ToUpperInvariant(word[0])}{word[1..]}"))}";
	}

	[GeneratedRegex("<script.*?</script>")]
	private static partial Regex ScriptTag();

	[GeneratedRegex(@"<style|\sstyle=|\son\w+=")]
	private static partial Regex InlineCode();

	[GeneratedRegex("data-texts=\"([^\"]*)\"")]
	private static partial Regex DataTexts();
}
