using AssetRipper.Assets.Collections;
using AssetRipper.Export.UnityProjects.UnityPackages;
using AssetRipper.Primitives;
using AssetRipper.Processing;
using System.Text.Json;

namespace AssetRipper.GUI.Web.MCP;

/// <summary>
/// Writes the overview of a loaded game that <c>game_summary</c>, <c>game_load</c> and <c>server_info</c> return.
/// </summary>
internal static class McpGameSummary
{
	/// <summary>
	/// The game's name: the product name, the platform folder name, or "Unknown".
	/// </summary>
	public static string GetName(GameData gameData)
	{
		string name = Path.GetFileNameWithoutExtension(UnityPackageExporter.GetPackageFileName(gameData));
		return name is "ExportedProject" or "" ? "Unknown" : name;
	}

	/// <summary>
	/// The scripting backend: Mono, IL2Cpp, CoreClr or Unknown.
	/// </summary>
	public static string GetBackend(GameData gameData) => gameData.AssemblyManager.ScriptingBackend.ToString();

	/// <summary>
	/// Writes the identifying fields of the game: name, Unity version, platform and backend, plus <c>versionWarning</c>
	/// when the game was made with a Unity version that is not fully supported (see <see cref="UnityVersionSupport"/>).
	/// </summary>
	public static void WriteIdentity(Utf8JsonWriter json, McpGameCache cache)
	{
		json.WriteString("name", GetName(cache.GameData));
		json.WriteString("unityVersion", cache.GameData.ProjectVersion.ToString());
		json.WriteString("platform", cache.Stats.Platform);
		json.WriteString("backend", GetBackend(cache.GameData));
		if (UnityVersionSupport.Evaluate(cache.Stats.UnityVersions.Where(version => version.Major != 0)) is { } warning)
		{
			json.WriteString("versionWarning", UnityVersionSupport.GetMessage(warning));
		}
	}

	/// <summary>
	/// Writes the summary object's fields.
	/// </summary>
	/// <param name="json">The writer, inside an object.</param>
	/// <param name="cache">The game.</param>
	/// <param name="topClasses">The number of classes to list, most frequent first.</param>
	/// <param name="maxScenes">The number of scenes to list.</param>
	public static void WriteFields(Utf8JsonWriter json, McpGameCache cache, int topClasses, int maxScenes)
	{
		McpGameStats stats = cache.Stats;
		WriteIdentity(json, cache);
		json.WriteStartArray("unityVersions");
		foreach (UnityVersion version in stats.UnityVersions.Take(5))
		{
			json.WriteStringValue(version.ToString());
		}
		json.WriteEndArray();

		json.WriteStartObject("counts");
		json.WriteNumber("bundles", stats.BundleCount);
		json.WriteNumber("collections", stats.CollectionCount);
		json.WriteNumber("assets", stats.AssetCount);
		json.WriteNumber("scenes", stats.Scenes.Count);
		json.WriteNumber("prefabs", stats.Prefabs.Count);
		json.WriteNumber("monoBehaviours", stats.MonoBehaviourCount);
		json.WriteNumber("monoBehavioursWithoutStructure", stats.StructurelessCount);
		json.WriteNumber("monoScripts", stats.MonoScripts.Count);
		json.WriteNumber("assemblies", cache.GameData.AssemblyManager.IsSet ? cache.GameData.AssemblyManager.GetAssemblies().Count() : 0);
		json.WriteNumber("resources", stats.Resources.Count);
		json.WriteNumber("failedFiles", stats.FailedFiles.Count);
		json.WriteNumber("unreadableAssets", stats.UnreadableCount);
		json.WriteEndObject();

		json.WriteStartArray("classes");
		foreach ((string className, int count) in stats.ClassCounts.OrderByDescending(p => p.Value).ThenBy(p => p.Key, StringComparer.Ordinal).Take(topClasses))
		{
			json.WriteStartObject();
			json.WriteString("class", className);
			json.WriteNumber("count", count);
			json.WriteEndObject();
		}
		json.WriteEndArray();

		json.WriteStartArray("scenes");
		foreach (SceneDefinition scene in stats.Scenes.Take(maxScenes))
		{
			json.WriteStartObject();
			json.WriteString("id", cache.SceneId(scene));
			json.WriteString("name", scene.Name);
			json.WriteString("path", scene.Path);
			json.WriteEndObject();
		}
		if (stats.Scenes.Count > maxScenes)
		{
			json.WriteStartObject();
			json.WriteNumber("$more", stats.Scenes.Count - maxScenes);
			json.WriteEndObject();
		}
		json.WriteEndArray();
		json.WriteNumber("generation", cache.Generation);
	}
}
