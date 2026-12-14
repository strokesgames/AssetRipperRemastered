using AsmResolver.DotNet;
using AssetRipper.Assets;
using AssetRipper.Export.UnityProjects.ScriptRecovery;
using AssetRipper.Export.UnityProjects.ScriptRecovery.JustMakeItCompile;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Packages;
using AssetRipper.Export.UnityProjects.Scripts;
using AssetRipper.Import.Structure.Assembly;
using AssetRipper.Import.Structure.Assembly.Managers;
using AssetRipper.Primitives;
using AssetRipper.SerializationLogic;
using AssetRipper.SourceGenerated.Classes.ClassID_114;
using AssetRipper.SourceGenerated.Classes.ClassID_115;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AssetRipper.GUI.Web.MCP.Tools;

/// <summary>
/// The tools that describe scripts and GUIDs: <c>script_list</c>, <c>script_get</c> and <c>guid_lookup</c>.
/// </summary>
/// <remarks>
/// Script GUIDs and fileIDs are deterministic, so they are computed with the export's own script exporter for the
/// current settings and are valid before any export. Other assets get a new GUID on every export, so their GUIDs are
/// only found by scanning an export's .meta files.
/// </remarks>
[McpServerToolType]
internal sealed partial class ScriptTools
{
	private static readonly string[] UnityCallbacks =
	[
		"Awake", "Start", "Update", "FixedUpdate", "LateUpdate", "OnEnable", "OnDisable", "OnDestroy", "OnValidate", "Reset",
		"OnGUI", "OnApplicationQuit", "OnApplicationPause", "OnApplicationFocus", "OnBecameVisible", "OnBecameInvisible",
		"OnTriggerEnter", "OnTriggerExit", "OnTriggerStay", "OnTriggerEnter2D", "OnTriggerExit2D", "OnTriggerStay2D",
		"OnCollisionEnter", "OnCollisionExit", "OnCollisionStay", "OnCollisionEnter2D", "OnCollisionExit2D", "OnCollisionStay2D",
		"OnMouseDown", "OnMouseUp", "OnMouseEnter", "OnMouseExit", "OnAnimatorMove", "OnAnimatorIK", "OnDrawGizmos",
		"OnRenderObject", "OnPreRender", "OnPostRender", "OnRenderImage", "OnStateEnter", "OnStateExit", "OnStateUpdate",
	];

	private static readonly string[] BuiltInGuids =
	[
		"0000000000000000d000000000000000",
		"0000000000000000e000000000000000",
		"0000000000000000f000000000000000",
	];

	[McpServerTool(Name = "script_list", ReadOnly = true, OpenWorld = false)]
	[Description("Scripts with assembly, ownership, instances and the GUID/fileID an export will use; or assemblies with ownership, export kind and package/shell status. Paged.")]
	public static CallToolResult ScriptList(
		[Description("scripts or assemblies.")] string view = "scripts",
		[Description("Part of the script's full name.")] string? query = null,
		[Description("Part of the assembly name.")] string? assembly = null,
		[Description("GameSource, UnityBuiltIn, Framework, UnityPackage, KnownThirdParty or UnknownExternal.")] string? ownership = null,
		[Description("Only scripts used by MonoBehaviours.")] bool usedOnly = false,
		[Description("Rows to skip.")] int? offset = null,
		[Description("Page size, 1-500.")] int limit = 25,
		[Description("nextCursor from the previous page.")] string? cursor = null,
		int maxBytes = McpResponse.DefaultMaxBytes)
	{
		return McpResults.Run("script_list", () =>
		{
			McpGameCache cache = McpGame.Require();
			if (view is not ("scripts" or "assemblies"))
			{
				throw McpToolException.Invalid($"Unknown view '{view}'.", "Use scripts or assemblies.");
			}
			ScriptOwnership? ownershipFilter = null;
			if (!string.IsNullOrEmpty(ownership))
			{
				ownershipFilter = Enum.GetValues<ScriptOwnership>().FirstOrDefault(o => string.Equals(o.ToString(), ownership, StringComparison.OrdinalIgnoreCase), (ScriptOwnership)(-1));
				if ((int)ownershipFilter.Value < 0)
				{
					throw McpToolException.Invalid($"Unknown ownership '{ownership}'.", $"Use one of: {string.Join(", ", Enum.GetNames<ScriptOwnership>())}.");
				}
			}
			ScriptRecoveryContext context = ScriptRecoveryContext.Get(cache.GameData, McpGame.Settings);
			ScriptGuidResolver resolver = cache.GetScriptResolver(McpGame.Settings);
			int filterHash = McpPaging.HashFilter(view, query, assembly, ownership, usedOnly.ToString());
			McpPaging paging = McpPaging.Resolve(offset, limit, cursor, 25, 500, cache.Generation, filterHash);
			McpResponse response = new(maxBytes);
			Utf8JsonWriter json = response.Json;
			json.WriteStartObject();
			json.WriteStartArray("items");
			int returned = 0;
			int total;
			if (view == "scripts")
			{
				List<IMonoScript> scripts = cache.Stats.MonoScripts
					.Where(s => McpText.ContainsIgnoreCase(s.GetFullName(), query)
						&& McpText.ContainsIgnoreCase(s.GetAssemblyNameFixed(), assembly)
						&& (ownershipFilter is null || context.GetOwnership(s.GetAssemblyNameFixed()) == ownershipFilter)
						&& (!usedOnly || cache.Stats.ScriptUsages.ContainsKey(s)))
					.OrderBy(s => s.GetFullName(), StringComparer.Ordinal)
					.ThenBy(s => s.GetAssemblyNameFixed(), StringComparer.Ordinal)
					.ToList();
				total = scripts.Count;
				foreach (IMonoScript script in scripts.Skip(paging.Offset).Take(paging.Limit))
				{
					byte[] item = McpResponse.Build(w => WriteScriptRow(w, cache, context, resolver, script));
					if (!response.Fits(item.Length))
					{
						break;
					}
					response.WriteRaw(item);
					returned++;
				}
			}
			else
			{
				List<AssemblyRow> assemblies = GetAssemblyRows(cache, context)
					.Where(a => McpText.ContainsIgnoreCase(a.Name, assembly ?? query)
						&& (ownershipFilter is null || a.Ownership == ownershipFilter)
						&& (!usedOnly || a.Instances > 0))
					.ToList();
				total = assemblies.Count;
				foreach (AssemblyRow row in assemblies.Skip(paging.Offset).Take(paging.Limit))
				{
					byte[] item = McpResponse.Build(w => WriteAssemblyRow(w, context, resolver, row));
					if (!response.Fits(item.Length))
					{
						break;
					}
					response.WriteRaw(item);
					returned++;
				}
			}
			json.WriteEndArray();
			paging.WriteFooter(json, total, returned, cache.Generation, filterHash);
			json.WriteStartObject("settings");
			json.WriteString("scriptExportMode", McpGame.Settings.ExportSettings.ScriptExportMode.ToString());
			json.WriteBoolean("restorePackageScriptReferences", McpGame.Settings.ExportSettings.RestorePackageScriptReferences);
			json.WriteBoolean("justMakeItCompile", McpGame.Settings.ExportSettings.JustMakeItCompile);
			json.WriteEndObject();
			json.WriteEndObject();
			return response.ToResult();
		});
	}

	[McpServerTool(Name = "script_get", ReadOnly = true, OpenWorld = false)]
	[Description("One script: base types, serialized fields, Unity callbacks, optional methods, export GUID/fileID, instances, and Level 3, JMIC and package status.")]
	public static CallToolResult ScriptGet(
		[Description("MonoScript or MonoBehaviour id.")] string? id = null,
		[Description("Full name such as Game.Door, instead of id.")] string? fullName = null,
		[Description("Assembly name, when fullName is ambiguous.")] string? assembly = null,
		[Description("Include serialized fields.")] bool includeFields = true,
		[Description("Include method names and parameter types.")] bool includeMethods = false,
		int maxBytes = McpResponse.DefaultMaxBytes)
	{
		return McpResults.Run("script_get", () =>
		{
			McpGameCache cache = McpGame.Require();
			IMonoScript script = ResolveScript(cache, id, fullName, assembly);
			IAssemblyManager assemblyManager = cache.GameData.AssemblyManager;
			ScriptRecoveryContext context = ScriptRecoveryContext.Get(cache.GameData, McpGame.Settings);
			ScriptGuidResolver resolver = cache.GetScriptResolver(McpGame.Settings);
			string scriptName = script.GetFullName();
			string assemblyName = script.GetAssemblyNameFixed();

			McpResponse response = new(maxBytes);
			Utf8JsonWriter json = response.Json;
			json.WriteStartObject();
			json.WriteString("id", cache.AssetId(script));
			json.WriteString("fullName", scriptName);
			json.WriteString("assembly", assemblyName);
			json.WriteString("ownership", context.GetOwnership(assemblyName).ToString());

			TypeDefinition? type = TryGetType(script, assemblyManager);
			json.WriteBoolean("present", type is not null);
			if (type is not null)
			{
				List<string> baseTypes = GetBaseTypes(type, assemblyManager.RuntimeContext);
				json.WriteStartArray("baseTypes");
				foreach (string baseType in baseTypes)
				{
					json.WriteStringValue(baseType);
				}
				json.WriteEndArray();
				json.WriteString("kind", baseTypes.Contains("UnityEngine.MonoBehaviour") ? "MonoBehaviour"
					: baseTypes.Contains("UnityEngine.ScriptableObject") ? "ScriptableObject"
					: "other");
				json.WriteStartArray("unityCallbacks");
				foreach (string callback in type.Methods.Select(m => m.Name?.ToString() ?? "").Where(UnityCallbacks.Contains).Distinct(StringComparer.Ordinal))
				{
					json.WriteStringValue(callback);
				}
				json.WriteEndArray();
			}

			if (includeFields)
			{
				SerializableType? serializable = TryGetSerializableType(script, assemblyManager, out string? failure);
				if (serializable is not null)
				{
					json.WriteStartArray("serializedFields");
					foreach (SerializableType.Field field in serializable.Fields)
					{
						if (!response.Fits(200))
						{
							break;
						}
						json.WriteStartObject();
						json.WriteString("name", field.Name);
						json.WriteString("type", field.Type.FullName + string.Concat(Enumerable.Repeat("[]", field.ArrayDepth)));
						json.WriteEndObject();
					}
					json.WriteEndArray();
				}
				else if (failure is not null)
				{
					json.WriteString("serializedFieldsError", McpText.Truncate(failure, 300));
				}
			}

			ScriptGuidResolver.ScriptMapping mapping = resolver.Resolve(script);
			json.WriteStartObject("mapping");
			json.WriteString("guid", mapping.Guid);
			json.WriteNumber("fileId", mapping.FileId);
			json.WriteString("export", mapping.ExportKind);
			if (mapping.Missing)
			{
				json.WriteBoolean("missingReference", true);
			}
			json.WriteEndObject();

			McpGameStats.ScriptUsage usage = cache.Stats.ScriptUsages.GetValueOrDefault(script);
			json.WriteStartObject("instances");
			json.WriteNumber("total", usage.Instances);
			json.WriteNumber("withoutStructure", usage.WithoutStructure);
			json.WriteEndObject();

			WriteRecovery(json, context, resolver, script, type, assemblyName);

			if (includeMethods && type is not null)
			{
				json.WriteStartObject("methods");
				json.WriteNumber("total", type.Methods.Count);
				json.WriteStartArray("items");
				int written = 0;
				foreach (MethodDefinition method in type.Methods)
				{
					string signature = $"{method.Name}({string.Join(", ", method.Parameters.Select(p => p.ParameterType.Name))})";
					if (!response.Fits(signature.Length + 60))
					{
						break;
					}
					json.WriteStringValue(signature);
					written++;
				}
				json.WriteEndArray();
				json.WriteBoolean("truncated", written < type.Methods.Count);
				json.WriteEndObject();
			}
			json.WriteEndObject();
			return response.ToResult();
		});
	}

	[McpServerTool(Name = "guid_lookup", ReadOnly = true, OpenWorld = false)]
	[Description("Find what a GUID is (script, assembly, built-in, package script, or a file in an export), or the GUID of a script, asset or exported file. Script GUIDs need no export.")]
	public static CallToolResult GuidLookup(
		[Description("32-character GUID to identify.")] string? guid = null,
		[Description("Part of a script's full name, to get its GUID and fileID.")] string? script = null,
		[Description("Asset id, to find its GUID in an export.")] string? assetId = null,
		[Description("File path in an export, absolute or relative to its root, to read its .meta GUID.")] string? path = null,
		[Description("Export folder; default: the last project export started through MCP.")] string? export = null)
	{
		return McpResults.Run("guid_lookup", () =>
		{
			if (new[] { guid, script, assetId, path }.Count(v => !string.IsNullOrWhiteSpace(v)) != 1)
			{
				throw McpToolException.Invalid("Give exactly one of guid, script, assetId or path.");
			}
			McpResponse response = new();
			Utf8JsonWriter json = response.Json;
			json.WriteStartObject();
			json.WriteStartArray("matches");
			int count = 0;
			bool truncated = false;
			string? exportRoot = export ?? McpJobs.LastExport(j => j.Kind == McpJobKind.Project && j.GetSnapshot().State == "Succeeded")?.Destination;
			ScanInfo? scan = null;

			if (!string.IsNullOrWhiteSpace(guid))
			{
				string wanted = guid.Trim().ToLowerInvariant();
				if (!GuidRegex().IsMatch(wanted))
				{
					throw McpToolException.Invalid($"'{guid}' is not a 32-character hexadecimal GUID.");
				}
				count += FindGuid(json, wanted, exportRoot, out scan);
			}
			else if (!string.IsNullOrWhiteSpace(script))
			{
				McpGameCache cache = McpGame.Require();
				ScriptGuidResolver resolver = cache.GetScriptResolver(McpGame.Settings);
				foreach (IMonoScript monoScript in cache.Stats.MonoScripts.Where(s => s.GetFullName().Contains(script, StringComparison.OrdinalIgnoreCase)).Take(100))
				{
					// A short query matches many scripts, so the list stops at the response budget.
					if (!response.Fits(600))
					{
						truncated = true;
						break;
					}
					WriteScriptMatch(json, cache, resolver, monoScript);
					count++;
				}
			}
			else if (!string.IsNullOrWhiteSpace(assetId))
			{
				McpGameCache cache = McpGame.Require();
				IUnityObjectBase asset = cache.ResolveAsset(assetId);
				if (asset is IMonoScript monoScript)
				{
					WriteScriptMatch(json, cache, cache.GetScriptResolver(McpGame.Settings), monoScript);
					count++;
				}
				else
				{
					string root = RequireExportRoot(exportRoot);
					Stopwatch stopwatch = Stopwatch.StartNew();
					string name = asset.GetBestName();
					int metaFiles = 0;
					foreach (string meta in EnumerateMetaFiles(root))
					{
						metaFiles++;
						string file = meta[..^".meta".Length];
						if (count < 20 && string.Equals(Path.GetFileNameWithoutExtension(file), name, StringComparison.OrdinalIgnoreCase) && ReadMetaGuid(meta) is { } fileGuid)
						{
							WriteFileMatch(json, fileGuid, root, file, asset.ClassName);
							count++;
						}
					}
					scan = new ScanInfo(root, metaFiles, stopwatch.ElapsedMilliseconds);
				}
			}
			else
			{
				string root = RequireExportRoot(exportRoot);
				string file = Path.IsPathFullyQualified(path!) ? path! : Path.Join(GetProjectRoot(root), path);
				string meta = file + ".meta";
				if (!File.Exists(meta))
				{
					throw new McpToolException(McpErrorCode.NotFound, $"'{meta}' does not exist.", "Paths are relative to the ExportedProject folder, e.g. Assets/Scripts/Door.cs.");
				}
				if (ReadMetaGuid(meta) is { } fileGuid)
				{
					WriteFileMatch(json, fileGuid, root, file, null);
					count++;
				}
			}
			json.WriteEndArray();
			json.WriteNumber("total", count);
			if (truncated)
			{
				json.WriteBoolean("truncated", true);
			}
			if (scan is { } info)
			{
				json.WriteStartObject("exportScanned");
				json.WriteString("root", info.Root);
				json.WriteNumber("metaFiles", info.MetaFiles);
				json.WriteNumber("ms", info.Milliseconds);
				json.WriteEndObject();
			}
			json.WriteString("note", "Script, assembly and built-in GUIDs are stable; other asset GUIDs are new on every export.");
			json.WriteEndObject();
			return response.ToResult();
		});
	}

	/// <summary>
	/// Resolves a MonoScript from an id (a MonoScript or a MonoBehaviour using it) or from its full name.
	/// </summary>
	internal static IMonoScript ResolveScript(McpGameCache cache, string? id, string? fullName, string? assembly)
	{
		if (!string.IsNullOrWhiteSpace(id))
		{
			return cache.ResolveAsset(id) switch
			{
				IMonoScript script => script,
				IMonoBehaviour { ScriptP: { } used } => used,
				IUnityObjectBase other => throw McpToolException.Invalid($"The asset is a {other.ClassName}, not a MonoScript or MonoBehaviour."),
			};
		}
		if (string.IsNullOrWhiteSpace(fullName))
		{
			throw McpToolException.Invalid("Give id or fullName.");
		}
		List<IMonoScript> matches = cache.Stats.MonoScripts
			.Where(s => string.Equals(s.GetFullName(), fullName, StringComparison.Ordinal) || string.Equals(s.ClassName_R.String, fullName, StringComparison.Ordinal))
			.Where(s => string.IsNullOrEmpty(assembly) || string.Equals(s.GetAssemblyNameFixed(), assembly, StringComparison.OrdinalIgnoreCase))
			.ToList();
		return matches.Count switch
		{
			0 => throw new McpToolException(McpErrorCode.NotFound, $"No script is named '{fullName}'.", "Find scripts with script_list query=..."),
			1 => matches[0],
			_ => throw McpToolException.Invalid($"{matches.Count} scripts are named '{fullName}': {string.Join(", ", matches.Take(5).Select(s => $"{s.GetFullName()} ({s.GetAssemblyNameFixed()})"))}.", "Pass assembly, or use the id."),
		};
	}

	private static void WriteScriptRow(Utf8JsonWriter json, McpGameCache cache, ScriptRecoveryContext context, ScriptGuidResolver resolver, IMonoScript script)
	{
		string assemblyName = script.GetAssemblyNameFixed();
		ScriptGuidResolver.ScriptMapping mapping = resolver.Resolve(script);
		json.WriteStartObject();
		json.WriteString("id", cache.AssetId(script));
		json.WriteString("name", script.GetFullName());
		json.WriteString("assembly", assemblyName);
		json.WriteString("ownership", context.GetOwnership(assemblyName).ToString());
		json.WriteBoolean("present", IsPresent(script, cache.GameData.AssemblyManager));
		json.WriteNumber("instances", cache.Stats.ScriptUsages.GetValueOrDefault(script).Instances);
		json.WriteString("guid", mapping.Guid);
		json.WriteNumber("fileId", mapping.FileId);
		json.WriteString("export", mapping.ExportKind);
		json.WriteEndObject();
	}

	private static void WriteAssemblyRow(Utf8JsonWriter json, ScriptRecoveryContext context, ScriptGuidResolver resolver, AssemblyRow row)
	{
		json.WriteStartObject();
		json.WriteString("name", row.Name);
		json.WriteString("ownership", row.Ownership.ToString());
		json.WriteString("export", resolver.GetExportKind(row.Name));
		json.WriteBoolean("present", row.Present);
		json.WriteNumber("monoScripts", row.MonoScripts);
		json.WriteNumber("instances", row.Instances);
		if (resolver.PackagePlan.TryGetDecision(row.Name, out PackageDecision? decision))
		{
			json.WriteStartObject("package");
			json.WriteString("name", decision.PackageName);
			if (decision.Version is not null)
			{
				json.WriteString("version", decision.Version);
			}
			json.WriteBoolean("restored", decision.Restored);
			json.WriteEndObject();
		}
		if (context.ShellReport?.Assemblies.FirstOrDefault(a => a.Name == row.Name) is { } shell)
		{
			json.WriteBoolean("shelled", shell.Shelled);
			if (shell.KeptCompiled)
			{
				json.WriteBoolean("keptCompiled", true);
			}
		}
		json.WriteEndObject();
	}

	private static List<AssemblyRow> GetAssemblyRows(McpGameCache cache, ScriptRecoveryContext context)
	{
		Dictionary<string, (int Scripts, int Instances)> counts = new(StringComparer.Ordinal);
		foreach (IMonoScript script in cache.Stats.MonoScripts)
		{
			string name = script.GetAssemblyNameFixed();
			(int scripts, int instances) = counts.GetValueOrDefault(name);
			counts[name] = (scripts + 1, instances + cache.Stats.ScriptUsages.GetValueOrDefault(script).Instances);
		}
		IAssemblyManager manager = cache.GameData.AssemblyManager;
		HashSet<string> present = manager.IsSet
			? manager.GetAssemblies().Select(a => a.Name?.ToString()).OfType<string>().ToHashSet(StringComparer.Ordinal)
			: [];
		return context.Ownership.Keys
			.Union(counts.Keys, StringComparer.Ordinal)
			.Order(StringComparer.Ordinal)
			.Select(name => new AssemblyRow(name, context.GetOwnership(name), present.Contains(name), counts.GetValueOrDefault(name).Scripts, counts.GetValueOrDefault(name).Instances))
			.ToList();
	}

	private static void WriteRecovery(Utf8JsonWriter json, ScriptRecoveryContext context, ScriptGuidResolver resolver, IMonoScript script, TypeDefinition? type, string assemblyName)
	{
		json.WriteStartObject("recovery");
		if (context.Level3Report is { } level3 && type?.FullName is { } typeName)
		{
			string prefix = typeName + "::";
			List<(string Method, string Pattern, RecoveryConfidence Confidence)> recovered = level3.RecoveredMethods.Where(m => m.Method.StartsWith(prefix, StringComparison.Ordinal)).ToList();
			List<(string Method, string Reason)> rejected = level3.RejectedMethods.Where(m => m.Method.StartsWith(prefix, StringComparison.Ordinal)).ToList();
			json.WriteStartObject("level3");
			json.WriteNumber("high", recovered.Count(m => m.Confidence == RecoveryConfidence.High));
			json.WriteNumber("rejected", rejected.Count);
			json.WriteStartArray("stubReasons");
			foreach (IGrouping<string, (string Method, string Reason)> reason in rejected.GroupBy(r => r.Reason, StringComparer.Ordinal).OrderByDescending(g => g.Count()).Take(5))
			{
				json.WriteStartObject();
				json.WriteString("reason", reason.Key);
				json.WriteNumber("count", reason.Count());
				json.WriteEndObject();
			}
			json.WriteEndArray();
			json.WriteEndObject();
		}
		if (context.ShellReport?.Assemblies.FirstOrDefault(a => a.Name == assemblyName) is ShellGenerationReport.AssemblyEntry shell)
		{
			json.WriteStartObject("justMakeItCompile");
			json.WriteBoolean("shelled", shell.Shelled);
			json.WriteBoolean("keptCompiled", shell.KeptCompiled);
			json.WriteString("reason", shell.Reason);
			json.WriteEndObject();
		}
		if (resolver.PackagePlan.TryGetDecision(assemblyName, out PackageDecision? decision))
		{
			json.WriteStartObject("package");
			json.WriteString("name", decision.PackageName);
			if (decision.Version is not null)
			{
				json.WriteString("version", decision.Version);
			}
			json.WriteBoolean("restored", decision.Restored);
			json.WriteBoolean("scriptMapped", resolver.PackagePlan.TryGetScriptGuid(script, out _));
			json.WriteString("reason", McpText.Truncate(decision.Reason, 300));
			json.WriteEndObject();
		}
		json.WriteEndObject();
	}

	private static int FindGuid(Utf8JsonWriter json, string guid, string? exportRoot, out ScanInfo? scan)
	{
		int count = 0;
		scan = null;
		if (BuiltInGuids.Contains(guid))
		{
			WriteMatch(json, guid, "builtin", "Unity built-in resources", null, null, "computed");
			count++;
		}
		if (McpGame.Current is { } gameData)
		{
			McpGameCache cache = McpGame.GetCache(gameData);
			ScriptRecoveryContext context = ScriptRecoveryContext.Get(gameData, McpGame.Settings);
			foreach ((string assemblyName, UnityGuid referenceGuid) in context.ReferenceAssemblies)
			{
				if (referenceGuid.ToString() == guid)
				{
					WriteMatch(json, guid, "builtin", assemblyName, null, null, "computed");
					count++;
				}
			}
			foreach (string assemblyName in context.Ownership.Keys)
			{
				if (ScriptHashing.CalculateAssemblyGuid(assemblyName).ToString() == guid)
				{
					WriteMatch(json, guid, "assembly", assemblyName, null, null, "computed");
					count++;
				}
			}
			ScriptGuidResolver resolver = cache.GetScriptResolver(McpGame.Settings);
			foreach (IMonoScript script in cache.Stats.MonoScripts)
			{
				if (count < 100 && resolver.Resolve(script).Guid == guid)
				{
					WriteScriptMatch(json, cache, resolver, script);
					count++;
				}
			}
			if (resolver.PackagePlan.TryGetScriptByGuid(UnityGuid.Parse(guid), out (string Package, string Assembly, string Namespace, string Class) packageScript))
			{
				string name = string.IsNullOrEmpty(packageScript.Namespace) ? packageScript.Class : $"{packageScript.Namespace}.{packageScript.Class}";
				WriteMatch(json, guid, "package", name, packageScript.Package, null, "packageIndex");
				count++;
			}
		}
		if (count == 0 && exportRoot is not null && Directory.Exists(exportRoot))
		{
			Stopwatch stopwatch = Stopwatch.StartNew();
			int metaFiles = 0;
			foreach (string meta in EnumerateMetaFiles(exportRoot))
			{
				metaFiles++;
				if (string.Equals(ReadMetaGuid(meta), guid, StringComparison.Ordinal))
				{
					WriteFileMatch(json, guid, exportRoot, meta[..^".meta".Length], null);
					count++;
					break;
				}
			}
			scan = new ScanInfo(exportRoot, metaFiles, stopwatch.ElapsedMilliseconds);
		}
		return count;
	}

	private static void WriteScriptMatch(Utf8JsonWriter json, McpGameCache cache, ScriptGuidResolver resolver, IMonoScript script)
	{
		ScriptGuidResolver.ScriptMapping mapping = resolver.Resolve(script);
		json.WriteStartObject();
		json.WriteString("guid", mapping.Guid);
		json.WriteNumber("fileId", mapping.FileId);
		json.WriteString("kind", "script");
		json.WriteString("name", script.GetFullName());
		json.WriteString("assembly", script.GetAssemblyNameFixed());
		json.WriteString("export", mapping.ExportKind);
		json.WriteString("assetId", cache.AssetId(script));
		json.WriteString("source", "computed");
		json.WriteEndObject();
	}

	private static void WriteMatch(Utf8JsonWriter json, string guid, string kind, string name, string? package, string? path, string source)
	{
		json.WriteStartObject();
		json.WriteString("guid", guid);
		json.WriteString("kind", kind);
		json.WriteString("name", name);
		if (package is not null)
		{
			json.WriteString("package", package);
		}
		if (path is not null)
		{
			json.WriteString("path", path);
		}
		json.WriteString("source", source);
		json.WriteEndObject();
	}

	private static void WriteFileMatch(Utf8JsonWriter json, string guid, string root, string file, string? className)
	{
		json.WriteStartObject();
		json.WriteString("guid", guid);
		json.WriteString("kind", "file");
		json.WriteString("name", Path.GetFileName(file));
		if (className is not null)
		{
			json.WriteString("class", className);
		}
		json.WriteString("path", Path.GetRelativePath(GetProjectRoot(root), file).Replace('\\', '/'));
		json.WriteString("source", "scan");
		json.WriteEndObject();
	}

	private static string RequireExportRoot(string? exportRoot)
	{
		if (exportRoot is null || !Directory.Exists(exportRoot))
		{
			throw new McpToolException(McpErrorCode.NotFound, "No export to scan.", "Pass export=<folder>, or export the project first with export_start.");
		}
		return exportRoot;
	}

	private static string GetProjectRoot(string exportRoot)
	{
		string project = Path.Join(exportRoot, "ExportedProject");
		return Directory.Exists(project) ? project : exportRoot;
	}

	private static IEnumerable<string> EnumerateMetaFiles(string exportRoot)
	{
		return Directory.EnumerateFiles(GetProjectRoot(exportRoot), "*.meta", SearchOption.AllDirectories);
	}

	/// <summary>
	/// Reads the GUID from the first lines of a .meta file.
	/// </summary>
	internal static string? ReadMetaGuid(string metaPath)
	{
		using StreamReader reader = new(metaPath);
		for (int i = 0; i < 8 && reader.ReadLine() is { } line; i++)
		{
			Match match = MetaGuidRegex().Match(line);
			if (match.Success)
			{
				return match.Groups[1].Value.ToLowerInvariant();
			}
		}
		return null;
	}

	private static TypeDefinition? TryGetType(IMonoScript script, IAssemblyManager assemblyManager)
	{
		try
		{
			return assemblyManager.IsSet && script.IsScriptPresents(assemblyManager) ? script.GetTypeDefinition(assemblyManager) : null;
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			return null;
		}
	}

	private static bool IsPresent(IMonoScript script, IAssemblyManager assemblyManager)
	{
		try
		{
			return assemblyManager.IsSet && script.IsScriptPresents(assemblyManager);
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			return false;
		}
	}

	private static SerializableType? TryGetSerializableType(IMonoScript script, IAssemblyManager assemblyManager, out string? failure)
	{
		try
		{
			return script.GetBehaviourType(assemblyManager, out failure);
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			failure = ex.Message;
			return null;
		}
	}

	private static List<string> GetBaseTypes(TypeDefinition type, RuntimeContext? runtimeContext)
	{
		List<string> result = [];
		ITypeDefOrRef? current = type.BaseType;
		for (int i = 0; i < 12 && current is not null; i++)
		{
			result.Add(current.FullName);
			TypeDefinition? resolved;
			try
			{
				resolved = current.TryResolve(runtimeContext, out TypeDefinition? definition) ? definition : null;
			}
			catch (Exception ex) when (ex is not OutOfMemoryException)
			{
				resolved = null;
			}
			current = resolved?.BaseType;
		}
		return result;
	}

	[GeneratedRegex("^[0-9a-f]{32}$")]
	private static partial Regex GuidRegex();

	[GeneratedRegex(@"guid:\s*([0-9a-fA-F]{32})")]
	private static partial Regex MetaGuidRegex();

	private readonly record struct AssemblyRow(string Name, ScriptOwnership Ownership, bool Present, int MonoScripts, int Instances);

	private readonly record struct ScanInfo(string Root, int MetaFiles, long Milliseconds);
}
