using AssetRipper.Assets.Bundles;
using AssetRipper.Assets.Collections;
using AssetRipper.IO.Files;
using AssetRipper.IO.Files.ResourceFiles;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using System.ComponentModel;
using System.Text.Json;
using Math = System.Math;

namespace AssetRipper.GUI.Web.MCP.Tools;

/// <summary>
/// The tools that list the game's files: <c>collection_list</c> and <c>failed_files</c>.
/// </summary>
/// <remarks>
/// They return as JSON what the web interface's bundle and failed file pages show as HTML.
/// </remarks>
[McpServerToolType]
internal sealed class CollectionTools
{
	[McpServerTool(Name = "collection_list", ReadOnly = true, OpenWorld = false)]
	[Description("List asset collections (files) with ids, kind, Unity version and asset counts; optionally resource and failed files. Paged.")]
	public static CallToolResult CollectionList(
		[Description("all, serialized, processed, virtual or scene.")] string kind = "all",
		[Description("Case-insensitive part of the collection name.")] string? nameContains = null,
		[Description("Only collections directly in this bundle id (b:..).")] string? bundle = null,
		[Description("Also list resource files.")] bool includeResources = false,
		[Description("Also list files that failed to load.")] bool includeFailed = false,
		[Description("Rows to skip.")] int? offset = null,
		[Description("Page size, 1-1000.")] int limit = 50,
		[Description("nextCursor from the previous page.")] string? cursor = null,
		int maxBytes = McpResponse.DefaultMaxBytes)
	{
		return McpResults.Run("collection_list", () =>
		{
			McpGameCache cache = McpGame.Require();
			if (kind is not ("all" or "serialized" or "processed" or "virtual" or "scene"))
			{
				throw McpToolException.Invalid($"Unknown kind '{kind}'.", "Use all, serialized, processed, virtual or scene.");
			}
			Bundle? onlyBundle = null;
			if (!string.IsNullOrEmpty(bundle))
			{
				onlyBundle = cache.TryResolveBundle(bundle) ?? throw new McpToolException(McpErrorCode.NotFound, $"No bundle has the id '{bundle}'.");
			}
			List<AssetCollection> collections = (onlyBundle?.Collections ?? cache.Bundle.FetchAssetCollections())
				.Where(c => MatchesKind(c, kind) && McpText.ContainsIgnoreCase(c.Name, nameContains))
				.ToList();

			int filterHash = McpPaging.HashFilter(kind, nameContains, bundle);
			McpPaging paging = McpPaging.Resolve(offset, limit, cursor, 50, 1000, cache.Generation, filterHash);
			McpResponse response = new(maxBytes);
			Utf8JsonWriter json = response.Json;
			json.WriteStartObject();
			json.WriteStartArray("items");
			int returned = 0;
			foreach (AssetCollection collection in collections.Skip(paging.Offset).Take(paging.Limit))
			{
				byte[] item = McpResponse.Build(w => WriteCollection(w, cache, collection));
				if (!response.Fits(item.Length + (includeResources || includeFailed ? 1500 : 0)))
				{
					break;
				}
				response.WriteRaw(item);
				returned++;
			}
			json.WriteEndArray();
			paging.WriteFooter(json, collections.Count, returned, cache.Generation, filterHash);

			if (includeResources)
			{
				WriteFileList(response, "resources", cache.Stats.Resources.Select(r => (cache.ResourceId(r.Bundle, r.Index), r.File.Name, (long?)r.File.Stream.Length)).ToList());
			}
			if (includeFailed)
			{
				WriteFileList(response, "failed", cache.Stats.FailedFiles.Select(f => (cache.FailedFileId(f.Bundle, f.Index), f.File.Name, (long?)null)).ToList());
			}
			json.WriteEndObject();
			return response.ToResult();
		});
	}

	[McpServerTool(Name = "failed_files", ReadOnly = true, OpenWorld = false)]
	[Description("Files that failed to load (with the first error line or stack trace), unreadable assets by class, and MonoBehaviours without structure by script.")]
	public static CallToolResult FailedFiles(
		[Description("Include stack traces.")] bool includeStackTrace = false,
		[Description("Characters per stack trace, 100-8000.")] int maxStackChars = 600,
		[Description("Rows to skip.")] int? offset = null,
		[Description("Page size, 1-500.")] int limit = 25,
		int maxBytes = McpResponse.DefaultMaxBytes)
	{
		return McpResults.Run("failed_files", () =>
		{
			McpGameCache cache = McpGame.Require();
			McpGameStats stats = cache.Stats;
			McpPaging paging = McpPaging.Resolve(offset, limit, null, 25, 500, cache.Generation, 0);
			int stackChars = Math.Clamp(maxStackChars, 100, 8000);
			McpResponse response = new(maxBytes);
			Utf8JsonWriter json = response.Json;
			json.WriteStartObject();
			WriteTopCounts(json, "unreadable", stats.UnreadableCount, stats.UnreadableByClass, "class");
			WriteTopCounts(json, "structureless", stats.StructurelessCount, stats.StructurelessByScript, "script");
			json.WriteStartArray("items");
			int returned = 0;
			foreach ((Bundle bundle, int index, FailedFile file) in stats.FailedFiles.Skip(paging.Offset).Take(paging.Limit))
			{
				byte[] item = McpResponse.Build(w =>
				{
					w.WriteStartObject();
					w.WriteString("id", cache.FailedFileId(bundle, index));
					w.WriteString("name", file.Name);
					if (!string.IsNullOrEmpty(file.FilePath))
					{
						w.WriteString("path", file.FilePath);
					}
					w.WriteString("bundle", bundle.Name);
					w.WriteString("error", McpText.Truncate(McpText.FirstLine(file.StackTrace), 300));
					if (includeStackTrace)
					{
						w.WriteString("stackTrace", McpText.Truncate(file.StackTrace, stackChars));
					}
					w.WriteEndObject();
				});
				if (!response.Fits(item.Length))
				{
					break;
				}
				response.WriteRaw(item);
				returned++;
			}
			json.WriteEndArray();
			paging.WriteFooter(json, stats.FailedFiles.Count, returned, cache.Generation, 0);
			json.WriteEndObject();
			return response.ToResult();
		});
	}

	private static bool MatchesKind(AssetCollection collection, string kind) => kind switch
	{
		"serialized" => collection is SerializedAssetCollection,
		"processed" => collection is ProcessedAssetCollection,
		"virtual" => collection is VirtualAssetCollection,
		"scene" => collection.IsScene,
		_ => true,
	};

	private static void WriteCollection(Utf8JsonWriter json, McpGameCache cache, AssetCollection collection)
	{
		json.WriteStartObject();
		json.WriteString("id", cache.CollectionId(collection));
		json.WriteString("name", collection.Name);
		json.WriteString("bundle", collection.Bundle.Name);
		json.WriteString("type", collection switch
		{
			SerializedAssetCollection => "serialized",
			ProcessedAssetCollection => "processed",
			VirtualAssetCollection => "virtual",
			_ => collection.GetType().Name,
		});
		json.WriteString("version", collection.Version.ToString());
		if (collection is SerializedAssetCollection)
		{
			json.WriteString("platform", collection.Platform.ToString());
		}
		json.WriteNumber("assets", collection.Count);
		if (collection.Scene is { } scene)
		{
			json.WriteString("scene", scene.Name);
		}
		json.WriteEndObject();
	}

	private static void WriteFileList(McpResponse response, string propertyName, List<(string Id, string Name, long? Bytes)> files)
	{
		const int MaxListed = 50;
		Utf8JsonWriter json = response.Json;
		json.WriteStartObject(propertyName);
		json.WriteNumber("total", files.Count);
		json.WriteStartArray("items");
		int written = 0;
		foreach ((string id, string name, long? bytes) in files.Take(MaxListed))
		{
			byte[] item = McpResponse.Build(w =>
			{
				w.WriteStartObject();
				w.WriteString("id", id);
				w.WriteString("name", name);
				if (bytes is not null)
				{
					w.WriteNumber("bytes", bytes.Value);
				}
				w.WriteEndObject();
			});
			if (!response.Fits(item.Length))
			{
				break;
			}
			response.WriteRaw(item);
			written++;
		}
		json.WriteEndArray();
		json.WriteBoolean("truncated", written < files.Count);
		json.WriteEndObject();
	}

	private static void WriteTopCounts(Utf8JsonWriter json, string propertyName, int total, Dictionary<string, int> counts, string keyName)
	{
		json.WriteStartObject(propertyName);
		json.WriteNumber("total", total);
		if (counts.Count > 0)
		{
			json.WriteStartArray("top");
			foreach ((string key, int count) in counts.OrderByDescending(p => p.Value).ThenBy(p => p.Key, StringComparer.Ordinal).Take(10))
			{
				json.WriteStartObject();
				json.WriteString(keyName, key);
				json.WriteNumber("count", count);
				json.WriteEndObject();
			}
			json.WriteEndArray();
		}
		json.WriteEndObject();
	}
}
