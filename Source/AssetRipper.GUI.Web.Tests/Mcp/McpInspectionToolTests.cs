using AssetRipper.Export.UnityProjects.Scripts;
using AssetRipper.GUI.Web.MCP;
using AssetRipper.GUI.Web.MCP.Tools;
using AssetRipper.GUI.Web.Tests.ExportJobs;
using ModelContextProtocol.Protocol;
using System.Text;
using System.Text.Json;

namespace AssetRipper.GUI.Web.Tests.Mcp;

/// <summary>
/// Calls the inspection tools on a small in-memory game.
/// </summary>
[NotInParallel(["Mcp", "GameFileLoader.Settings"])]
internal class McpInspectionToolTests
{
	[Test]
	public async Task ToolsReportNotLoadedWithoutAGame()
	{
		using McpGameScope scope = new(null);

		using (Assert.Multiple())
		{
			await Assert.That(GameFileLoader.IsLoaded).IsFalse();
			await Assert.That(McpResult.ErrorCode(GameTools.GameSummary())).IsEqualTo("NotLoaded");
			await Assert.That(McpResult.ErrorCode(AssetTools.AssetSearch(query: "x"))).IsEqualTo("NotLoaded");
			await Assert.That(McpResult.ErrorCode(SceneTools.SceneHierarchy())).IsEqualTo("NotLoaded");
			await Assert.That(McpResult.Json(GameTools.GameSummary()).GetProperty("error").GetProperty("hint").GetString()).Contains("game_load");
		}
	}

	[Test]
	public async Task GameSummaryCountsTheGame()
	{
		McpTestGame game = McpTestGame.Create();
		using McpGameScope scope = new(game.GameData);
		JsonElement summary = McpResult.Json(GameTools.GameSummary());
		JsonElement counts = summary.GetProperty("counts");

		using (Assert.Multiple())
		{
			await Assert.That(counts.GetProperty("scenes").GetInt32()).IsEqualTo(1);
			await Assert.That(counts.GetProperty("monoScripts").GetInt32()).IsEqualTo(1);
			await Assert.That(counts.GetProperty("monoBehaviours").GetInt32()).IsEqualTo(1);
			await Assert.That(counts.GetProperty("failedFiles").GetInt32()).IsEqualTo(0);
			await Assert.That(summary.GetProperty("scenes")[0].GetProperty("name").GetString()).IsEqualTo("Main");
			await Assert.That(summary.GetProperty("classes").EnumerateArray().Any(c => c.GetProperty("class").GetString() == "GameObject" && c.GetProperty("count").GetInt32() == 3)).IsTrue();
		}
	}

	[Test]
	public async Task AssetSearchFiltersAndPages()
	{
		McpTestGame game = McpTestGame.Create();
		using McpGameScope scope = new(game.GameData);
		JsonElement first = McpResult.Json(AssetTools.AssetSearch(className: "GameObject", limit: 2));
		string cursor = first.GetProperty("nextCursor").GetString()!;
		JsonElement second = McpResult.Json(AssetTools.AssetSearch(className: "GameObject", limit: 2, cursor: cursor));
		CallToolResult stale = AssetTools.AssetSearch(className: "Transform", limit: 2, cursor: cursor);

		using (Assert.Multiple())
		{
			await Assert.That(first.GetProperty("total").GetInt32()).IsEqualTo(3);
			await Assert.That(first.GetProperty("returned").GetInt32()).IsEqualTo(2);
			await Assert.That(first.GetProperty("truncated").GetBoolean()).IsTrue();
			await Assert.That(McpResult.Strings(first.GetProperty("items"), "name").First()).IsEqualTo("Child");
			await Assert.That(second.GetProperty("offset").GetInt32()).IsEqualTo(2);
			await Assert.That(second.GetProperty("returned").GetInt32()).IsEqualTo(1);
			await Assert.That(second.TryGetProperty("nextCursor", out _)).IsFalse();
			await Assert.That(McpResult.ErrorCode(stale)).IsEqualTo("StaleCursor");
		}
	}

	[Test]
	public async Task AssetSearchByScriptFindsTheScriptAndItsBehaviours()
	{
		McpTestGame game = McpTestGame.Create();
		using McpGameScope scope = new(game.GameData);
		JsonElement result = McpResult.Json(AssetTools.AssetSearch(script: "Game.Door", sort: "class"));

		using (Assert.Multiple())
		{
			await Assert.That(result.GetProperty("total").GetInt32()).IsEqualTo(2);
			await Assert.That(string.Join(",", McpResult.Strings(result.GetProperty("items"), "class"))).IsEqualTo("MonoBehaviour,MonoScript");
			await Assert.That(result.GetProperty("items")[0].GetProperty("script").GetString()).IsEqualTo("Game.Door");
		}
	}

	[Test]
	public async Task AssetGetReturnsInfoContentAndFields()
	{
		McpTestGame game = McpTestGame.Create();
		using McpGameScope scope = new(game.GameData);
		string id = McpGame.Require().AssetId(game.Door);
		JsonElement full = McpResult.Json(AssetTools.AssetGet(id));
		JsonElement fields = McpResult.Json(AssetTools.AssetGet(id, view: "info", fieldPaths: ["m_Name", "m_Nope"]));
		CallToolResult missing = AssetTools.AssetGet(id, fieldPaths: ["m_Nope"]);

		using (Assert.Multiple())
		{
			await Assert.That(full.GetProperty("info").GetProperty("class").GetString()).IsEqualTo("GameObject");
			await Assert.That(full.GetProperty("info").GetProperty("scene").GetString()).StartsWith("s:");
			await Assert.That(full.GetProperty("info").GetProperty("refs").GetProperty("transform").GetString()).StartsWith("a:");
			await Assert.That(full.GetProperty("content").GetProperty("m_Name").GetString()).IsEqualTo("Door");
			await Assert.That(fields.GetProperty("fields").GetProperty("m_Name").GetString()).IsEqualTo("Door");
			await Assert.That(fields.GetProperty("missing")[0].GetString()).StartsWith("m_Nope");
			await Assert.That(McpResult.ErrorCode(missing)).IsEqualTo("NotFound");
			await Assert.That(McpResult.Json(missing).GetProperty("error").GetProperty("hint").GetString()).Contains("m_Name");
		}
	}

	[Test]
	public async Task AssetGetAcceptsAlternativeIds()
	{
		McpTestGame game = McpTestGame.Create();
		using McpGameScope scope = new(game.GameData);
		string byName = $"{game.Collection.Name}#{game.Notes.PathID}";
		string byPath = Paths.PathExtensions.GetPath(game.Notes).ToJson();

		using (Assert.Multiple())
		{
			await Assert.That(McpResult.Json(AssetTools.AssetGet(byName, view: "info")).GetProperty("info").GetProperty("name").GetString()).IsEqualTo("Notes");
			await Assert.That(McpResult.Json(AssetTools.AssetGet(byPath, view: "info")).GetProperty("info").GetProperty("name").GetString()).IsEqualTo("Notes");
			await Assert.That(McpResult.ErrorCode(AssetTools.AssetGet("a::0:999999"))).IsEqualTo("NotFound");
			await Assert.That(McpResult.ErrorCode(AssetTools.AssetGet("nonsense"))).IsEqualTo("InvalidArgument");
		}
	}

	[Test]
	public async Task AssetGetPagesText()
	{
		McpTestGame game = McpTestGame.Create();
		game.Notes.Script_C49 = new string('t', 3000);
		using McpGameScope scope = new(game.GameData);
		string id = McpGame.Require().AssetId(game.Notes);
		JsonElement first = McpResult.Json(AssetTools.AssetGet(id, view: "text", maxBytes: 1024));
		int next = first.GetProperty("textPage").GetProperty("nextTextOffset").GetInt32();
		JsonElement second = McpResult.Json(AssetTools.AssetGet(id, view: "text", textOffset: next, maxBytes: 32768));

		using (Assert.Multiple())
		{
			await Assert.That(first.GetProperty("textPage").GetProperty("total").GetInt32()).IsEqualTo(3000);
			await Assert.That(first.GetProperty("text").GetString()!.Length).IsEqualTo(next);
			await Assert.That(second.GetProperty("text").GetString()!.Length).IsEqualTo(3000 - next);
			await Assert.That(second.GetProperty("textPage").TryGetProperty("nextTextOffset", out _)).IsFalse();
		}
	}

	[Test]
	public async Task TextPagesOfEscapedAndMultiByteTextStayWithinTheBudget()
	{
		McpTestGame game = McpTestGame.Create();
		// A control character is escaped to six bytes, a CJK character takes three and an emoji is a surrogate pair.
		string original = string.Concat(Enumerable.Repeat("a中\u0001😀", 500));
		game.Notes.Script_C49 = original;
		using McpGameScope scope = new(game.GameData);
		string id = McpGame.Require().AssetId(game.Notes);
		StringBuilder pages = new();
		int largest = 0;
		int offset = 0;
		for (int i = 0; i < 200; i++)
		{
			string text = McpResult.Text(AssetTools.AssetGet(id, view: "text", textOffset: offset, maxBytes: 1024));
			largest = int.Max(largest, Encoding.UTF8.GetByteCount(text));
			using JsonDocument document = JsonDocument.Parse(text);
			JsonElement page = document.RootElement;
			pages.Append(page.GetProperty("text").GetString());
			if (!page.GetProperty("textPage").TryGetProperty("nextTextOffset", out JsonElement next))
			{
				break;
			}
			offset = next.GetInt32();
		}

		using (Assert.Multiple())
		{
			await Assert.That(largest <= 1024).IsTrue().Because($"the largest page was {largest} bytes");
			await Assert.That(pages.ToString()).IsEqualTo(original).Because("the pages must not drop or split characters");
		}
	}

	[Test]
	public async Task GuidLookupOfAShortScriptQueryStaysWithinTheBudget()
	{
		McpTestGame game = McpTestGame.Create();
		for (int i = 0; i < 80; i++)
		{
			game.AddScript("Game.Doors.Variants", $"DoorVariant{i:D2}");
		}
		using McpGameScope scope = new(game.GameData);
		string text = McpResult.Text(ScriptTools.GuidLookup(script: "Door"));
		JsonElement lookup = McpResult.Json(ScriptTools.GuidLookup(script: "Door"));

		using (Assert.Multiple())
		{
			await Assert.That(Encoding.UTF8.GetByteCount(text) <= 8192).IsTrue().Because($"the result was {Encoding.UTF8.GetByteCount(text)} bytes");
			await Assert.That(lookup.GetProperty("truncated").GetBoolean()).IsTrue();
			await Assert.That(lookup.GetProperty("matches").GetArrayLength()).IsGreaterThan(0);
		}
	}

	[Test]
	public async Task AssetRefsListsBothDirections()
	{
		McpTestGame game = McpTestGame.Create();
		using McpGameScope scope = new(game.GameData);
		McpGameCache cache = McpGame.Require();
		JsonElement refs = McpResult.Json(AssetTools.AssetRefs(cache.AssetId(game.Door), direction: "both"));
		List<string> incoming = refs.GetProperty("incoming").GetProperty("items").EnumerateArray().Select(i => i.GetProperty("from").GetProperty("class").GetString()!).ToList();

		using (Assert.Multiple())
		{
			await Assert.That(refs.GetProperty("outgoing").GetProperty("total").GetInt32()).IsEqualTo(2).Because("the Door has a Transform and a MonoBehaviour");
			await Assert.That(incoming.Contains("Transform")).IsTrue();
			await Assert.That(incoming.Contains("MonoBehaviour")).IsTrue();
			await Assert.That(incoming.Contains("SceneHierarchyObject")).IsTrue();
		}
	}

	[Test]
	public async Task SceneHierarchyListsScenesAndTheTree()
	{
		McpTestGame game = McpTestGame.Create();
		using McpGameScope scope = new(game.GameData);
		JsonElement scenes = McpResult.Json(SceneTools.SceneHierarchy());
		JsonElement tree = McpResult.Json(SceneTools.SceneHierarchy(scene: "Main"));
		JsonElement filtered = McpResult.Json(SceneTools.SceneHierarchy(scene: "Main", component: "Door"));
		JsonElement subtree = McpResult.Json(SceneTools.SceneHierarchy(root: McpGame.Require().AssetId(game.Root)));

		using (Assert.Multiple())
		{
			await Assert.That(scenes.GetProperty("scenes")[0].GetProperty("roots").GetInt32()).IsEqualTo(2);
			await Assert.That(scenes.GetProperty("scenes")[0].GetProperty("gameObjects").GetInt32()).IsEqualTo(3);
			await Assert.That(tree.GetProperty("totalNodes").GetInt32()).IsEqualTo(3);
			await Assert.That(string.Join(",", McpResult.Strings(tree.GetProperty("nodes"), "name"))).IsEqualTo("Root,Child,Door");
			await Assert.That(tree.GetProperty("nodes")[1].GetProperty("p").GetInt32()).IsEqualTo(0);
			await Assert.That(tree.GetProperty("nodes")[2].GetProperty("comps")[0].GetString()).IsEqualTo("Door");
			await Assert.That(string.Join(",", McpResult.Strings(filtered.GetProperty("nodes"), "name"))).IsEqualTo("Door");
			await Assert.That(string.Join(",", McpResult.Strings(subtree.GetProperty("nodes"), "name"))).IsEqualTo("Root,Child");
		}
	}

	[Test]
	public async Task SceneHierarchyPagesByNode()
	{
		McpTestGame game = McpTestGame.Create(extraGameObjects: 40);
		using McpGameScope scope = new(game.GameData);
		JsonElement page = McpResult.Json(SceneTools.SceneHierarchy(scene: "Main", maxNodes: 10));
		JsonElement next = McpResult.Json(SceneTools.SceneHierarchy(scene: "Main", maxNodes: 10, offset: 10));

		using (Assert.Multiple())
		{
			await Assert.That(page.GetProperty("totalNodes").GetInt32()).IsEqualTo(43);
			await Assert.That(page.GetProperty("returned").GetInt32()).IsEqualTo(10);
			await Assert.That(page.GetProperty("nextOffset").GetInt32()).IsEqualTo(10);
			await Assert.That(next.GetProperty("nodes")[0].GetProperty("i").GetInt32()).IsEqualTo(10);
		}
	}

	[Test]
	public async Task GameObjectComponentsShowTheScriptMapping()
	{
		McpTestGame game = McpTestGame.Create();
		using McpGameScope scope = new(game.GameData);
		McpGameCache cache = McpGame.Require();
		JsonElement result = McpResult.Json(SceneTools.GameObjectComponents(cache.AssetId(game.DoorBehaviour), includeFields: true, includeChildren: true));
		JsonElement behaviour = result.GetProperty("components").EnumerateArray().Single(c => c.GetProperty("class").GetString() == "MonoBehaviour");

		using (Assert.Multiple())
		{
			await Assert.That(result.GetProperty("gameObject").GetProperty("name").GetString()).IsEqualTo("Door");
			await Assert.That(result.GetProperty("gameObject").GetProperty("path").GetString()).IsEqualTo("Door");
			await Assert.That(behaviour.GetProperty("script").GetProperty("name").GetString()).IsEqualTo("Game.Door");
			await Assert.That(behaviour.GetProperty("script").GetProperty("guid").GetString()).IsEqualTo(ScriptHashing.CalculateScriptGuid(game.DoorScript).ToString());
			await Assert.That(behaviour.GetProperty("script").GetProperty("fileId").GetInt64()).IsEqualTo(11500000);
			await Assert.That(behaviour.GetProperty("fields").ValueKind).IsEqualTo(JsonValueKind.Object);
			await Assert.That(behaviour.GetProperty("fields").TryGetProperty("m_Script", out _)).IsFalse().Because("fields every component has are left out");
			await Assert.That(result.GetProperty("childCount").GetInt32()).IsEqualTo(0);
		}
	}

	[Test]
	public async Task ScriptToolsReportTheScript()
	{
		McpTestGame game = McpTestGame.Create();
		using McpGameScope scope = new(game.GameData);
		string guid = ScriptHashing.CalculateScriptGuid(game.DoorScript).ToString();
		JsonElement list = McpResult.Json(ScriptTools.ScriptList(query: "Door"));
		JsonElement assemblies = McpResult.Json(ScriptTools.ScriptList(view: "assemblies", assembly: "Assembly-CSharp"));
		JsonElement script = McpResult.Json(ScriptTools.ScriptGet(fullName: "Game.Door"));
		JsonElement lookup = McpResult.Json(ScriptTools.GuidLookup(guid: guid.ToUpperInvariant()));
		JsonElement builtIn = McpResult.Json(ScriptTools.GuidLookup(guid: "0000000000000000e000000000000000"));

		using (Assert.Multiple())
		{
			await Assert.That(list.GetProperty("total").GetInt32()).IsEqualTo(1);
			await Assert.That(list.GetProperty("items")[0].GetProperty("guid").GetString()).IsEqualTo(guid);
			await Assert.That(list.GetProperty("items")[0].GetProperty("instances").GetInt32()).IsEqualTo(1);
			await Assert.That(list.GetProperty("items")[0].GetProperty("ownership").GetString()).IsEqualTo("GameSource");
			await Assert.That(assemblies.GetProperty("items")[0].GetProperty("monoScripts").GetInt32()).IsEqualTo(1);
			await Assert.That(script.GetProperty("mapping").GetProperty("guid").GetString()).IsEqualTo(guid);
			await Assert.That(script.GetProperty("present").GetBoolean()).IsFalse().Because("the test game has no assemblies");
			await Assert.That(script.GetProperty("instances").GetProperty("total").GetInt32()).IsEqualTo(1);
			await Assert.That(lookup.GetProperty("matches")[0].GetProperty("name").GetString()).IsEqualTo("Game.Door");
			await Assert.That(lookup.GetProperty("matches")[0].GetProperty("source").GetString()).IsEqualTo("computed");
			await Assert.That(builtIn.GetProperty("matches")[0].GetProperty("kind").GetString()).IsEqualTo("builtin");
			await Assert.That(McpResult.ErrorCode(ScriptTools.GuidLookup(guid: "xyz"))).IsEqualTo("InvalidArgument");
		}
	}

	[Test]
	public async Task AssetSaveWritesOneFileAndKeepsExistingFiles()
	{
		McpTestGame game = McpTestGame.Create();
		using McpGameScope scope = new(game.GameData);
		using TempFolder temp = new(nameof(AssetSaveWritesOneFileAndKeepsExistingFiles));
		string id = McpGame.Require().AssetId(game.Notes);
		JsonElement text = McpResult.Json(AssetSaveTools.AssetSave(id, temp.FullName + Path.DirectorySeparatorChar));
		string file = text.GetProperty("path").GetString()!;
		CallToolResult again = AssetSaveTools.AssetSave(id, file, kind: "text");
		JsonElement yaml = McpResult.Json(AssetSaveTools.AssetSave(id, Path.Combine(temp.FullName, "notes.asset"), kind: "yaml"));
		JsonElement replaced = McpResult.Json(AssetSaveTools.AssetSave(id, file, kind: "text", overwrite: true));

		using (Assert.Multiple())
		{
			await Assert.That(text.GetProperty("kind").GetString()).IsEqualTo("text");
			await Assert.That(File.ReadAllText(file)).IsEqualTo("Line one\nLine two");
			await Assert.That(McpResult.ErrorCode(again)).IsEqualTo("Refused");
			await Assert.That(File.ReadAllText(yaml.GetProperty("path").GetString()!)).Contains("m_Name: Notes");
			await Assert.That(replaced.GetProperty("bytes").GetInt32()).IsEqualTo(17);
			await Assert.That(McpResult.ErrorCode(AssetSaveTools.AssetSave(id, "relative/path.txt"))).IsEqualTo("InvalidArgument");
		}
	}

	[Test]
	public async Task CollectionsAndFailedFilesAreListed()
	{
		McpTestGame game = McpTestGame.Create();
		using McpGameScope scope = new(game.GameData);
		JsonElement collections = McpResult.Json(CollectionTools.CollectionList(kind: "scene"));
		JsonElement failed = McpResult.Json(CollectionTools.FailedFiles());

		using (Assert.Multiple())
		{
			await Assert.That(collections.GetProperty("total").GetInt32()).IsEqualTo(1);
			await Assert.That(collections.GetProperty("items")[0].GetProperty("scene").GetString()).IsEqualTo("Main");
			await Assert.That(failed.GetProperty("total").GetInt32()).IsEqualTo(0);
			await Assert.That(failed.GetProperty("unreadable").GetProperty("total").GetInt32()).IsEqualTo(0);
			await Assert.That(McpResult.ErrorCode(CollectionTools.CollectionList(kind: "weird"))).IsEqualTo("InvalidArgument");
		}
	}

	[Test]
	public async Task RecoveryPlanNeedsNoExport()
	{
		McpTestGame game = McpTestGame.Create();
		using McpGameScope scope = new(game.GameData);
		JsonElement plan = McpResult.Json(RecoveryTools.RecoveryReport(source: "plan", include: "findings,packages"));

		using (Assert.Multiple())
		{
			await Assert.That(plan.GetProperty("source").GetString()).IsEqualTo("plan");
			await Assert.That(plan.GetProperty("findings").ValueKind).IsEqualTo(JsonValueKind.Array);
			await Assert.That(plan.GetProperty("settings").GetProperty("justMakeItCompile").GetBoolean()).IsFalse();
		}
	}

	[Test]
	public async Task ServerInfoDescribesTheLoadedGame()
	{
		McpTestGame game = McpTestGame.Create();
		using McpGameScope scope = new(game.GameData);
		JsonElement info = McpResult.Json(ServerTools.ServerInfo());

		using (Assert.Multiple())
		{
			await Assert.That(info.GetProperty("loaded").GetBoolean()).IsTrue();
			await Assert.That(info.GetProperty("game").GetProperty("unityVersion").GetString()).IsEqualTo(game.GameData.ProjectVersion.ToString());
			await Assert.That(info.GetProperty("remasteredFeatures").EnumerateArray().Any(f => f.GetString() == "ScriptContentLevel3")).IsTrue();
		}
	}
}
