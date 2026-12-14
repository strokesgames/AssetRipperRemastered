using AssetRipper.Assets;
using AssetRipper.Assets.Collections;
using AssetRipper.Assets.Metadata;
using AssetRipper.Export.UnityProjects;
using AssetRipper.Export.UnityProjects.Scripts;
using AssetRipper.GUI.Web.Pages.Assets;
using AssetRipper.Import.AssetCreation;
using AssetRipper.Import.Structure.Assembly;
using AssetRipper.SourceGenerated.Classes.ClassID_114;
using AssetRipper.SourceGenerated.Classes.ClassID_115;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.Yaml;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using System.ComponentModel;
using System.Globalization;
using System.Text.Json;
using Math = System.Math;

namespace AssetRipper.GUI.Web.MCP.Tools;

/// <summary>
/// The tools that find and read assets: <c>asset_search</c>, <c>asset_get</c> and <c>asset_refs</c>.
/// </summary>
/// <remarks>
/// <c>asset_get</c> writes the same data as the web interface's JSON, YAML and text views, but bounded: lists, byte
/// arrays, strings and depth are cut with explicit markers, and a field path selects one value of a large asset.
/// </remarks>
[McpServerToolType]
internal sealed class AssetTools
{
	[McpServerTool(Name = "asset_search", ReadOnly = true, OpenWorld = false)]
	[Description("Find assets by name part, class, class id, script, collection, scene, path id or original path. Returns ids for asset_get. Paged.")]
	public static CallToolResult AssetSearch(
		[Description("Case-insensitive part of the asset name.")] string? query = null,
		[Description("Class names, comma-separated, e.g. GameObject,Material.")] string? className = null,
		[Description("Unity class id, e.g. 114.")] int? classId = null,
		[Description("Part of a script's full name; matches MonoScripts and the MonoBehaviours using them.")] string? script = null,
		[Description("Collection id (c:..) or part of its name.")] string? collection = null,
		[Description("Scene id (s:..) or name.")] string? scene = null,
		[Description("Exact path id.")] long? pathId = null,
		[Description("Part of the original asset path.")] string? originalPath = null,
		[Description("true: only assets that could not be read.")] bool? unreadable = null,
		[Description("name, class, pathId or none (load order).")] string sort = "name",
		[Description("Rows to skip.")] int? offset = null,
		[Description("Page size, 1-500.")] int limit = 25,
		[Description("nextCursor from the previous page.")] string? cursor = null,
		int maxBytes = McpResponse.DefaultMaxBytes)
	{
		return McpResults.Run("asset_search", () =>
		{
			McpGameCache cache = McpGame.Require();
			IEnumerable<McpGameStats.SearchEntry> matches = cache.Stats.SearchIndex;
			if (!string.IsNullOrEmpty(query))
			{
				matches = matches.Where(e => e.Name.Contains(query, StringComparison.OrdinalIgnoreCase));
			}
			if (McpText.SplitList(className) is { Length: > 0 } classes)
			{
				matches = matches.Where(e => classes.Contains(e.ClassName, StringComparer.OrdinalIgnoreCase));
			}
			if (classId is { } id)
			{
				matches = matches.Where(e => e.Asset.ClassID == id);
			}
			if (!string.IsNullOrEmpty(script))
			{
				matches = matches.Where(e => McpText.ContainsIgnoreCase(e.ScriptName, script) && e.ScriptName is not null);
			}
			if (!string.IsNullOrEmpty(collection))
			{
				if (collection.StartsWith("c:", StringComparison.Ordinal) || collection.StartsWith("s:", StringComparison.Ordinal))
				{
					AssetCollection only = cache.TryResolveCollection(collection) ?? throw new McpToolException(McpErrorCode.NotFound, $"No collection has the id '{collection}'.");
					matches = matches.Where(e => e.Asset.Collection == only);
				}
				else
				{
					matches = matches.Where(e => e.Asset.Collection.Name.Contains(collection, StringComparison.OrdinalIgnoreCase));
				}
			}
			if (!string.IsNullOrEmpty(scene))
			{
				SceneDefinition only = cache.TryResolveScene(scene) ?? throw new McpToolException(McpErrorCode.NotFound, $"No scene matches '{scene}'.", "List scenes with scene_hierarchy.");
				matches = matches.Where(e => e.Scene == only);
			}
			if (pathId is { } path)
			{
				matches = matches.Where(e => e.Asset.PathID == path);
			}
			if (!string.IsNullOrEmpty(originalPath))
			{
				matches = matches.Where(e => McpText.ContainsIgnoreCase(e.Asset.OriginalPath, originalPath) && e.Asset.OriginalPath is not null);
			}
			if (unreadable is { } onlyUnreadable)
			{
				matches = matches.Where(e => (e.Asset is UnreadableObject) == onlyUnreadable);
			}
			List<McpGameStats.SearchEntry> results = sort switch
			{
				"name" => matches.OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ThenBy(e => e.ClassName, StringComparer.Ordinal).ToList(),
				"class" => matches.OrderBy(e => e.ClassName, StringComparer.Ordinal).ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToList(),
				"pathId" => matches.OrderBy(e => e.Asset.PathID).ToList(),
				"none" => matches.ToList(),
				_ => throw McpToolException.Invalid($"Unknown sort '{sort}'.", "Use name, class, pathId or none."),
			};

			int filterHash = McpPaging.HashFilter(query, className, classId?.ToString(CultureInfo.InvariantCulture), script, collection, scene, pathId?.ToString(CultureInfo.InvariantCulture), originalPath, unreadable?.ToString(), sort);
			McpPaging paging = McpPaging.Resolve(offset, limit, cursor, 25, 500, cache.Generation, filterHash);
			McpResponse response = new(maxBytes);
			Utf8JsonWriter json = response.Json;
			json.WriteStartObject();
			json.WriteStartArray("items");
			int returned = 0;
			foreach (McpGameStats.SearchEntry entry in results.Skip(paging.Offset).Take(paging.Limit))
			{
				byte[] item = McpResponse.Build(w =>
				{
					w.WriteStartObject();
					w.WriteString("id", cache.AssetId(entry.Asset));
					w.WriteString("name", McpText.Truncate(entry.Name, 200));
					w.WriteString("class", entry.ClassName);
					w.WriteString("collection", entry.Asset.Collection.Name);
					if (entry.Scene is not null)
					{
						w.WriteString("scene", entry.Scene.Name);
					}
					if (entry.Asset.OriginalPath is { } assetPath)
					{
						w.WriteString("path", assetPath);
					}
					if (entry.ScriptName is not null && entry.Asset is not IMonoScript)
					{
						w.WriteString("script", entry.ScriptName);
					}
					w.WriteEndObject();
				});
				if (!response.Fits(item.Length + 600))
				{
					break;
				}
				response.WriteRaw(item);
				returned++;
			}
			json.WriteEndArray();
			paging.WriteFooter(json, results.Count, returned, cache.Generation, filterHash);
			if (results.Count > 0)
			{
				json.WriteStartArray("byClass");
				foreach (IGrouping<string, McpGameStats.SearchEntry> group in results.GroupBy(e => e.ClassName, StringComparer.Ordinal).OrderByDescending(g => g.Count()).Take(10))
				{
					json.WriteStartObject();
					json.WriteString("class", group.Key);
					json.WriteNumber("count", group.Count());
					json.WriteEndObject();
				}
				json.WriteEndArray();
			}
			json.WriteEndObject();
			return response.ToResult();
		});
	}

	[McpServerTool(Name = "asset_get", ReadOnly = true, OpenWorld = false)]
	[Description("Read an asset: info, bounded JSON content (or only fieldPaths like m_Materials[0]), YAML or text. Lists end with {\"$more\":N}; byte arrays are summarized.")]
	public static CallToolResult AssetGet(
		[Description("Asset id from asset_search, or '<collection name>#<pathId>'.")] string id,
		[Description("Comma-separated: info, json, yaml, text.")] string view = "info,json",
		[Description("Only these fields, e.g. m_Name, m_Materials[0], m_SavedProperties.m_Colors.")] string[]? fieldPaths = null,
		[Description("Deepest nesting written, 1-32.")] int maxDepth = 6,
		[Description("Items per list, 0-1000.")] int maxArrayItems = 20,
		[Description("Character offset for yaml and text paging.")] int textOffset = 0,
		[Description("Also list outgoing references.")] bool includeDependencies = false,
		int maxBytes = McpResponse.DefaultMaxBytes)
	{
		return McpResults.Run("asset_get", () =>
		{
			McpGameCache cache = McpGame.Require();
			IUnityObjectBase asset = cache.ResolveAsset(id);
			string[] views = McpText.SplitList(view);
			if (views.Length == 0 || views.Any(v => v is not ("info" or "json" or "yaml" or "text")))
			{
				throw McpToolException.Invalid($"Unknown view '{view}'.", "Use info, json, yaml or text, comma-separated.");
			}
			McpResponse response = new(maxBytes);
			Utf8JsonWriter json = response.Json;
			json.WriteStartObject();
			if (views.Contains("info"))
			{
				json.WritePropertyName("info");
				WriteInfo(json, cache, asset);
			}
			bool truncated = false;
			if (views.Contains("json") || fieldPaths is { Length: > 0 })
			{
				truncated |= WriteContent(response, cache, asset, fieldPaths, Math.Clamp(maxDepth, 1, 32), Math.Clamp(maxArrayItems, 0, 1000));
			}
			if (views.Contains("yaml"))
			{
				truncated |= WriteTextPage(response, "yaml", () => GetYaml(asset), textOffset);
			}
			if (views.Contains("text"))
			{
				truncated |= WriteTextPage(response, "text", () => GetText(asset), textOffset);
			}
			if (includeDependencies)
			{
				truncated |= WriteOutgoing(response, cache, asset, "dependencies", false, new McpPaging(0, 50));
			}
			json.WriteBoolean("truncated", truncated);
			json.WriteEndObject();
			return response.ToResult();
		});
	}

	[McpServerTool(Name = "asset_refs", ReadOnly = true, OpenWorld = false)]
	[Description("References from an asset (out) or to it (in, from a reverse index built on first use). Each item gives the field and the other asset's id.")]
	public static CallToolResult AssetRefs(
		[Description("Asset id.")] string id,
		[Description("out, in or both.")] string direction = "out",
		[Description("Include null references (out only).")] bool includeNull = false,
		[Description("Rows to skip in each direction.")] int? offset = null,
		[Description("Page size per direction, 1-1000.")] int limit = 50,
		int maxBytes = McpResponse.DefaultMaxBytes)
	{
		return McpResults.Run("asset_refs", () =>
		{
			McpGameCache cache = McpGame.Require();
			IUnityObjectBase asset = cache.ResolveAsset(id);
			if (direction is not ("out" or "in" or "both"))
			{
				throw McpToolException.Invalid($"Unknown direction '{direction}'.", "Use out, in or both.");
			}
			McpPaging paging = McpPaging.Resolve(offset, limit, null, 50, 1000, cache.Generation, 0);
			McpResponse response = new(maxBytes);
			Utf8JsonWriter json = response.Json;
			json.WriteStartObject();
			json.WriteString("id", cache.AssetId(asset));
			bool truncated = false;
			if (direction is "out" or "both")
			{
				truncated |= WriteOutgoing(response, cache, asset, "outgoing", includeNull, paging);
			}
			if (direction is "in" or "both")
			{
				truncated |= WriteIncoming(response, cache, asset, paging);
			}
			json.WriteBoolean("truncated", truncated);
			json.WriteEndObject();
			return response.ToResult();
		});
	}

	/// <summary>
	/// Writes <c>{"id","name","class"}</c> for an asset.
	/// </summary>
	internal static void WriteReference(Utf8JsonWriter json, McpGameCache cache, IUnityObjectBase asset)
	{
		json.WriteStartObject();
		json.WriteString("id", cache.AssetId(asset));
		json.WriteString("name", McpText.Truncate(asset.GetBestName(), 200));
		json.WriteString("class", asset.ClassName);
		json.WriteEndObject();
	}

	/// <summary>
	/// Resolves a reference of <paramref name="asset"/> to an asset id, for the JSON walker.
	/// </summary>
	internal static Func<int, long, string?> CreateResolver(McpGameCache cache, IUnityObjectBase asset)
	{
		return (fileId, pathId) => asset.Collection.TryGetAsset(fileId, pathId) is { } target ? cache.AssetId(target) : null;
	}

	/// <summary>
	/// Writes the asset's information object, like the web interface's Information tab.
	/// </summary>
	internal static void WriteInfo(Utf8JsonWriter json, McpGameCache cache, IUnityObjectBase asset)
	{
		json.WriteStartObject();
		json.WriteString("id", cache.AssetId(asset));
		json.WriteString("name", McpText.Truncate(asset.GetBestName(), 300));
		json.WriteString("class", asset.ClassName);
		json.WriteNumber("classId", asset.ClassID);
		json.WriteNumber("pathId", asset.PathID);
		json.WriteString("collection", cache.CollectionId(asset.Collection));
		json.WriteString("collectionName", asset.Collection.Name);
		if (asset.Collection.Scene is { } scene)
		{
			json.WriteString("scene", cache.SceneId(scene));
		}
		if (asset.MainAsset is { } main && main != asset)
		{
			json.WriteString("mainAsset", cache.AssetId(main));
		}
		if (asset.OriginalPath is { } originalPath)
		{
			json.WriteString("originalPath", originalPath);
		}
		if (asset.OverridePath is { } overridePath)
		{
			json.WriteString("overridePath", overridePath);
		}
		if (!string.IsNullOrEmpty(asset.AssetBundleName))
		{
			json.WriteString("assetBundleName", asset.AssetBundleName);
		}
		if (asset is UnreadableObject)
		{
			json.WriteBoolean("unreadable", true);
		}
		json.WriteStartArray("data");
		foreach (string kind in AssetSaveTools.GetAvailableKinds(asset))
		{
			json.WriteStringValue(kind);
		}
		json.WriteEndArray();
		List<(string Name, IUnityObjectBase Target)> references = AssetSaveTools.GetKeyReferences(asset).ToList();
		if (references.Count > 0)
		{
			json.WriteStartObject("refs");
			foreach ((string name, IUnityObjectBase target) in references)
			{
				json.WriteString(name, cache.AssetId(target));
			}
			json.WriteEndObject();
		}
		if (asset is IMonoScript script)
		{
			ScriptGuidResolver.ScriptMapping mapping = cache.GetScriptResolver(McpGame.Settings).Resolve(script);
			json.WriteStartObject("script");
			json.WriteString("fullName", script.GetFullName());
			json.WriteString("assembly", script.GetAssemblyNameFixed());
			json.WriteString("guid", mapping.Guid);
			json.WriteNumber("fileId", mapping.FileId);
			json.WriteString("export", mapping.ExportKind);
			json.WriteEndObject();
		}
		else if (asset is IMonoBehaviour behaviour)
		{
			json.WriteBoolean("structure", behaviour.Structure is not null);
		}
		json.WriteEndObject();
	}

	private static bool WriteContent(McpResponse response, McpGameCache cache, IUnityObjectBase asset, string[]? fieldPaths, int maxDepth, int maxArrayItems)
	{
		Utf8JsonWriter json = response.Json;
		Func<int, long, string?> resolver = CreateResolver(cache, asset);
		if (fieldPaths is not { Length: > 0 })
		{
			BoundedAssetJsonWalker walker = new(null, maxDepth, maxArrayItems, Math.Max(256, response.Remaining - 150), resolveReference: resolver);
			byte[]? content = walker.Write(asset);
			json.WritePropertyName("content");
			if (content is null)
			{
				json.WriteNullValue();
			}
			else
			{
				response.WriteRaw(content);
			}
			WriteOmitted(json, walker);
			return walker.Truncated;
		}

		bool truncated = false;
		List<string> missing = [];
		List<string> available = [];
		List<(string Path, byte[] Value, BoundedAssetJsonWalker Walker)> found = [];
		int budget = Math.Max(256, (response.Remaining - 150) / fieldPaths.Length);
		foreach (string fieldPath in fieldPaths)
		{
			BoundedAssetJsonWalker walker = new(fieldPath, maxDepth, maxArrayItems, budget, resolveReference: resolver);
			byte[]? value = walker.Write(asset);
			if (value is null)
			{
				missing.Add($"{fieldPath}: {walker.MissReason}");
				if (available.Count == 0)
				{
					available.AddRange(walker.RootFieldNames);
				}
			}
			else
			{
				found.Add((fieldPath, value, walker));
			}
		}
		if (found.Count == 0)
		{
			throw new McpToolException(McpErrorCode.NotFound, string.Join(" ", missing), $"Fields: {McpText.Truncate(string.Join(", ", available), 1500)}");
		}
		json.WriteStartObject("fields");
		foreach ((string path, byte[] value, BoundedAssetJsonWalker walker) in found)
		{
			json.WritePropertyName(path);
			response.WriteRaw(value);
			truncated |= walker.Truncated;
		}
		json.WriteEndObject();
		if (missing.Count > 0)
		{
			json.WriteStartArray("missing");
			foreach (string miss in missing)
			{
				json.WriteStringValue(miss);
			}
			json.WriteEndArray();
		}
		return truncated;
	}

	private static void WriteOmitted(Utf8JsonWriter json, BoundedAssetJsonWalker walker)
	{
		if (!walker.Truncated && walker.SummarizedBytes == 0)
		{
			return;
		}
		json.WriteStartObject("omitted");
		json.WriteNumber("items", walker.OmittedItems);
		json.WriteNumber("fields", walker.OmittedFields);
		json.WriteNumber("depthCuts", walker.DepthCuts);
		json.WriteNumber("cutStrings", walker.CutStrings);
		json.WriteNumber("summarizedBytes", walker.SummarizedBytes);
		json.WriteEndObject();
	}

	private static bool WriteTextPage(McpResponse response, string propertyName, Func<string> getText, int textOffset)
	{
		string text;
		try
		{
			text = getText();
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			throw new McpToolException(McpErrorCode.Failed, $"The {propertyName} view could not be created: {ex.Message}");
		}
		int start = Math.Clamp(textOffset, 0, text.Length);
		// Escaping and multi-byte characters make the encoded page larger than its character count, so it is measured.
		int length = McpText.FitJsonString(text, start, Math.Max(256, response.Remaining - 200));
		string page = text.Substring(start, length);
		Utf8JsonWriter json = response.Json;
		json.WriteString(propertyName, page);
		json.WriteStartObject($"{propertyName}Page");
		json.WriteNumber("offset", start);
		json.WriteNumber("length", length);
		json.WriteNumber("total", text.Length);
		if (start + length < text.Length)
		{
			json.WriteNumber("nextTextOffset", start + length);
		}
		json.WriteEndObject();
		return start + length < text.Length || start > 0;
	}

	/// <summary>
	/// The asset's YAML document, as the web interface's YAML view and the Unity project export write it.
	/// </summary>
	internal static string GetYaml(IUnityObjectBase asset)
	{
		using StringWriter stringWriter = new(CultureInfo.InvariantCulture);
		stringWriter.NewLine = "\n";
		YamlWriter writer = new();
		writer.WriteHead(stringWriter);
		YamlDocument document = new YamlWalker().ExportYamlDocument(asset, ExportIdHandler.GetMainExportID(asset));
		writer.WriteDocument(document);
		writer.WriteTail(stringWriter);
		return stringWriter.ToString();
	}

	/// <summary>
	/// The asset's text: shader source, text asset content, or a script stub.
	/// </summary>
	internal static string GetText(IUnityObjectBase asset)
	{
		if (asset is IMonoScript script)
		{
			// The web interface also shows a stub; decompiling single scripts is not available there either.
			return EmptyScript.GetContent(script);
		}
		if (!AssetAPI.HasText(asset))
		{
			throw new McpToolException(McpErrorCode.NotFound, $"A {asset.ClassName} has no text view.", "Use the json or yaml view.");
		}
		return AssetAPI.TryGetText(asset);
	}

	private static bool WriteOutgoing(McpResponse response, McpGameCache cache, IUnityObjectBase asset, string propertyName, bool includeNull, McpPaging paging)
	{
		List<(string Field, PPtr Pointer)> all = ReferenceIndex.FetchDependencies(asset).ToList();
		List<(string Field, PPtr Pointer)> references = includeNull ? all : all.Where(p => !p.Pointer.IsNull).ToList();
		Utf8JsonWriter json = response.Json;
		json.WriteStartObject(propertyName);
		json.WriteNumber("total", references.Count);
		if (all.Count >= ReferenceIndex.MaxReferencesPerAsset)
		{
			json.WriteBoolean("capped", true);
		}
		json.WriteStartArray("items");
		int returned = 0;
		foreach ((string field, PPtr pointer) in references.Skip(paging.Offset).Take(paging.Limit))
		{
			byte[] item = McpResponse.Build(w =>
			{
				w.WriteStartObject();
				w.WriteString("field", field);
				if (pointer.IsNull)
				{
					w.WriteString("state", "null");
				}
				else if (asset.Collection.TryGetAsset(pointer) is { } target)
				{
					w.WritePropertyName("target");
					WriteReference(w, cache, target);
				}
				else
				{
					w.WriteString("state", "missing");
					w.WriteNumber("fileId", pointer.FileID);
					w.WriteNumber("pathId", pointer.PathID);
				}
				w.WriteEndObject();
			});
			if (!response.Fits(item.Length + 300))
			{
				break;
			}
			response.WriteRaw(item);
			returned++;
		}
		json.WriteEndArray();
		json.WriteNumber("offset", paging.Offset);
		json.WriteNumber("returned", returned);
		json.WriteEndObject();
		return paging.Offset + returned < references.Count;
	}

	private static bool WriteIncoming(McpResponse response, McpGameCache cache, IUnityObjectBase asset, McpPaging paging)
	{
		ReferenceIndex index = cache.References;
		IReadOnlyList<ReferenceIndex.Edge> edges = index.GetIncoming(asset);
		Utf8JsonWriter json = response.Json;
		json.WriteStartObject("incoming");
		json.WriteNumber("total", edges.Count);
		json.WriteStartArray("items");
		int returned = 0;
		foreach (ReferenceIndex.Edge edge in edges.Skip(paging.Offset).Take(paging.Limit))
		{
			byte[] item = McpResponse.Build(w =>
			{
				w.WriteStartObject();
				w.WriteString("field", edge.Field);
				w.WritePropertyName("from");
				WriteReference(w, cache, edge.Source);
				w.WriteEndObject();
			});
			if (!response.Fits(item.Length + 200))
			{
				break;
			}
			response.WriteRaw(item);
			returned++;
		}
		json.WriteEndArray();
		json.WriteNumber("offset", paging.Offset);
		json.WriteNumber("returned", returned);
		json.WriteNumber("indexBuiltMs", index.BuildMilliseconds);
		json.WriteEndObject();
		return paging.Offset + returned < edges.Count;
	}
}
