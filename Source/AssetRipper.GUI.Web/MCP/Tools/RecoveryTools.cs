using AssetRipper.Export.Configuration;
using AssetRipper.Export.UnityProjects.ScriptRecovery;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Packages;
using AssetRipper.Import.Logging;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using System.ComponentModel;
using System.Text.Json;
using Math = System.Math;

namespace AssetRipper.GUI.Web.MCP.Tools;

/// <summary>
/// The <c>recovery_report</c> tool: the script recovery report of an export, or a prediction from the loaded game,
/// with findings that name the settings that address them.
/// </summary>
[McpServerToolType]
internal sealed class RecoveryTools
{
	private static readonly string[] Sections = ["findings", "references", "missing", "packages", "jmic", "level3", "decompilerErrors"];

	private static readonly string[] PostProcessedNetworkingAssemblies = ["Unity.Netcode.Runtime", "Mirror", "FishNet.Runtime", "Mirage"];

	[McpServerTool(Name = "recovery_report", ReadOnly = true, OpenWorld = false)]
	[Description("Script recovery results of the last export, a path, or a plan from the loaded game: references, missing scripts, packages, JMIC, Level 3, decompiler errors, and findings with setting fixes.")]
	public static CallToolResult RecoveryReport(
		[Description("lastExport, path or plan (no export; predicts from the loaded game and settings).")] string source = "lastExport",
		[Description("Export folder for source=path.")] string? path = null,
		[Description("Comma-separated: findings, references, missing, packages, jmic, level3, decompilerErrors.")] string include = "findings,references,packages",
		[Description("Rows per list, 1-500.")] int maxItems = 20,
		[Description("Missing references to skip.")] int offset = 0,
		int maxBytes = 16384)
	{
		return McpResults.Run("recovery_report", () =>
		{
			string[] wanted = McpText.SplitList(include);
			if (wanted.Any(s => !Sections.Contains(s)))
			{
				throw McpToolException.Invalid($"Unknown section in '{include}'.", $"Use {string.Join(", ", Sections)}.");
			}
			string? exportRoot = source switch
			{
				"lastExport" => McpJobs.LastExport(j => j.Kind == McpJobKind.Project)?.Destination
					?? throw new McpToolException(McpErrorCode.NotFound, "No project export was started through MCP.", "Use source=path with an export folder, or source=plan."),
				"path" => string.IsNullOrWhiteSpace(path) ? throw McpToolException.Invalid("source=path needs path.") : path,
				"plan" => null,
				_ => throw McpToolException.Invalid($"Unknown source '{source}'.", "Use lastExport, path or plan."),
			};
			if (source == "plan" && McpGame.Current is null)
			{
				throw McpToolException.NotLoaded();
			}
			int items = Math.Clamp(maxItems, 1, 500);
			FullConfiguration settings = McpGame.Settings;
			RecoveryEvidence evidence = CollectEvidence(settings);
			using JsonDocument? report = exportRoot is null ? null : RecoveryReportFile.TryRead(exportRoot);
			if (exportRoot is not null && report is null)
			{
				throw new McpToolException(McpErrorCode.NotFound, $"'{exportRoot}' has no script recovery report.",
					"The report is written when ScriptContentLevel is Level3, JustMakeItCompile or RestorePackageScriptReferences is on. Use source=plan for a prediction.");
			}
			List<MissingReference> missing = exportRoot is null ? [] : RecoveryReportFile.ReadMissing(exportRoot);
			if (report is not null)
			{
				AddReportEvidence(evidence, report.RootElement, missing);
			}

			McpResponse response = new(maxBytes);
			Utf8JsonWriter json = response.Json;
			json.WriteStartObject();
			json.WriteString("source", source);
			if (exportRoot is not null)
			{
				json.WriteString("export", exportRoot);
			}
			json.WriteStartObject("settings");
			json.WriteString("scriptContentLevel", settings.ImportSettings.ScriptContentLevel.ToString());
			json.WriteString("scriptExportMode", settings.ExportSettings.ScriptExportMode.ToString());
			json.WriteBoolean("justMakeItCompile", settings.ExportSettings.JustMakeItCompile);
			json.WriteBoolean("restorePackageScriptReferences", settings.ExportSettings.RestorePackageScriptReferences);
			json.WriteEndObject();
			if (McpGame.Current is { } gameData)
			{
				json.WriteString("unityVersion", gameData.ProjectVersion.ToString());
				json.WriteString("backend", McpGameSummary.GetBackend(gameData));
			}

			if (wanted.Contains("findings"))
			{
				RecoveryFindings.Write(json, RecoveryFindings.Evaluate(evidence), 3);
			}
			JsonElement root = report?.RootElement ?? default;
			if (wanted.Contains("references") && report is not null && root.TryGetProperty("references", out JsonElement references))
			{
				json.WritePropertyName("references");
				references.WriteTo(json);
			}
			if (wanted.Contains("missing") && exportRoot is not null)
			{
				WriteMissing(response, missing, evidence.MissingReferences, Math.Max(0, offset), items);
			}
			if (wanted.Contains("packages"))
			{
				WritePackages(response, report is not null ? root : null, items);
			}
			if (wanted.Contains("jmic") && report is not null && root.TryGetProperty("justMakeItCompileReport", out JsonElement jmic))
			{
				WriteScalars(json, "jmic", jmic, items);
			}
			if (wanted.Contains("level3") && report is not null && root.TryGetProperty("level3Report", out JsonElement level3))
			{
				WriteScalars(json, "level3", level3, Math.Min(items, 10));
			}
			if (wanted.Contains("decompilerErrors") && report is not null && root.TryGetProperty("decompilerErrors", out JsonElement errors))
			{
				json.WriteStartObject("decompilerErrors");
				json.WriteNumber("total", root.TryGetProperty("decompilerErrorCount", out JsonElement count) ? count.GetInt32() : errors.GetArrayLength());
				json.WriteStartArray("items");
				foreach (JsonElement error in errors.EnumerateArray().Take(items))
				{
					if (!response.Fits(400))
					{
						break;
					}
					json.WriteStringValue(McpText.Truncate(error.GetString() ?? "", 300));
				}
				json.WriteEndArray();
				json.WriteEndObject();
			}
			json.WriteEndObject();
			return response.ToResult();
		});
	}

	/// <summary>
	/// Collects the evidence that does not depend on an export: the loaded game and the log.
	/// </summary>
	internal static RecoveryEvidence CollectEvidence(FullConfiguration settings)
	{
		RecoveryEvidence evidence = new(settings);
		if (McpGame.Current is { } gameData)
		{
			McpGameCache cache = McpGame.GetCache(gameData);
			McpGameStats stats = cache.Stats;
			evidence.Backend = McpGameSummary.GetBackend(gameData);
			evidence.MonoScripts = stats.MonoScripts.Count;
			evidence.Unreadable = stats.UnreadableCount;
			evidence.FailedFiles = stats.FailedFiles.Count;
			evidence.Structureless = stats.StructurelessCount;
			evidence.StructurelessExamples.AddRange(stats.StructurelessByScript.OrderByDescending(p => p.Value).Take(3).Select(p => $"{p.Key} ({p.Value})"));
			ScriptRecoveryContext context = ScriptRecoveryContext.Get(gameData, settings);
			evidence.PackageAssemblies = context.Ownership.Count(p => p.Value == ScriptOwnership.UnityPackage);
			evidence.NetcodeAssemblies.AddRange(context.Ownership.Keys.Where(PostProcessedNetworkingAssemblies.Contains));
			evidence.NativeAnalysisAvailable = context.Level3Report?.NativeAnalysisAvailable;
			evidence.DecompilerErrors = context.DecompilerErrors.Count;
			evidence.DecompilerErrorExamples.AddRange(context.DecompilerErrors.Take(3));
			evidence.ScriptLoadProblem = context.ScriptLoadProblem;
			evidence.LoadedApk = McpJobs.LastLoad()?.Paths.Any(p => p.EndsWith(".apk", StringComparison.OrdinalIgnoreCase)) == true;
		}

		McpJob? load = McpJobs.LastLoad();
		LogMark now = McpLogCollector.Shared.Mark();
		List<LogEntry> messages = McpLogCollector.Shared.GetMessages(load?.StartMark.Sequence ?? 0, now.Sequence, false, out _);
		foreach (LogEntry entry in messages)
		{
			if (entry.Text.StartsWith("Dependency '", StringComparison.Ordinal) && entry.Text.EndsWith("' wasn't found", StringComparison.Ordinal))
			{
				evidence.MissingDependencyWarnings++;
				if (evidence.MissingDependencyExamples.Count < 3)
				{
					evidence.MissingDependencyExamples.Add(entry.Text);
				}
			}
			else if (entry.Level == LogType.Error && entry.Text.StartsWith("Could not initialize assembly manager", StringComparison.Ordinal))
			{
				evidence.AssemblyManagerFailures++;
			}
			else if (entry.Text.StartsWith("Unable to convert '", StringComparison.Ordinal) && entry.Text.EndsWith("' to bitmap", StringComparison.Ordinal))
			{
				evidence.BitmapWarnings++;
			}
		}
		return evidence;
	}

	private static void AddReportEvidence(RecoveryEvidence evidence, JsonElement root, List<MissingReference> missing)
	{
		if (root.TryGetProperty("references", out JsonElement references) && references.TryGetProperty("Missing", out JsonElement missingCount))
		{
			evidence.MissingReferences = missingCount.GetInt64();
		}
		evidence.MissingExamples.AddRange(missing.Take(3).Select(m => $"{m.AssetPath}: {m.GameObjectPath} ({m.Script})"));
		if (root.TryGetProperty("decompilerErrorCount", out JsonElement errors) && errors.GetInt64() > evidence.DecompilerErrors)
		{
			evidence.DecompilerErrors = errors.GetInt64();
			if (evidence.DecompilerErrorExamples.Count == 0 && root.TryGetProperty("decompilerErrors", out JsonElement list))
			{
				evidence.DecompilerErrorExamples.AddRange(list.EnumerateArray().Take(3).Select(e => e.GetString() ?? ""));
			}
		}
		if (root.TryGetProperty("level3Report", out JsonElement level3) && level3.TryGetProperty("nativeAnalysisAvailable", out JsonElement native))
		{
			evidence.NativeAnalysisAvailable = native.ValueKind == JsonValueKind.True;
		}
	}

	private static void WriteMissing(McpResponse response, List<MissingReference> missing, long reportedTotal, int offset, int items)
	{
		Utf8JsonWriter json = response.Json;
		json.WriteStartObject("missing");
		// The Markdown report lists at most 500 references, so the JSON report's count is the total.
		json.WriteNumber("total", Math.Max(reportedTotal, missing.Count));
		if (reportedTotal > missing.Count)
		{
			json.WriteNumber("listed", missing.Count);
		}
		json.WriteStartArray("items");
		int returned = 0;
		foreach (MissingReference reference in missing.Skip(offset).Take(items))
		{
			byte[] item = McpResponse.Build(w =>
			{
				w.WriteStartObject();
				w.WriteString("asset", reference.AssetPath);
				w.WriteString("gameObject", reference.GameObjectPath);
				w.WriteString("guid", reference.Guid);
				w.WriteString("fileId", reference.FileId);
				w.WriteString("script", reference.Script);
				w.WriteString("reason", reference.Reason);
				w.WriteEndObject();
			});
			if (!response.Fits(item.Length + 500))
			{
				break;
			}
			response.WriteRaw(item);
			returned++;
		}
		json.WriteEndArray();
		json.WriteNumber("offset", offset);
		json.WriteNumber("returned", returned);
		json.WriteEndObject();
	}

	private static void WritePackages(McpResponse response, JsonElement? report, int items)
	{
		Utf8JsonWriter json = response.Json;
		json.WriteStartArray("packages");
		if (report is { } root && root.TryGetProperty("packages", out JsonElement packages) && packages.ValueKind == JsonValueKind.Array)
		{
			foreach (JsonElement package in packages.EnumerateArray().Take(items))
			{
				if (!response.Fits(400))
				{
					break;
				}
				json.WriteStartObject();
				foreach (JsonProperty property in package.EnumerateObject())
				{
					if (property.Name is "candidates" or "source")
					{
						continue;
					}
					json.WritePropertyName(property.Name);
					if (property.Value.ValueKind == JsonValueKind.String)
					{
						json.WriteStringValue(McpText.Truncate(property.Value.GetString() ?? "", 200));
					}
					else
					{
						property.Value.WriteTo(json);
					}
				}
				json.WriteEndObject();
			}
		}
		else if (report is null && McpGame.Current is { } gameData)
		{
			// A prediction: the plan the export would use, which is only computed when the setting is on.
			FullConfiguration settings = McpGame.Settings;
			ScriptRecoveryContext context = ScriptRecoveryContext.Get(gameData, settings);
			if (settings.ExportSettings.RestorePackageScriptReferences)
			{
				foreach (PackageDecision decision in context.EnsurePackagePlan(settings).Decisions.Take(items))
				{
					if (!response.Fits(300))
					{
						break;
					}
					json.WriteStartObject();
					json.WriteString("name", decision.PackageName);
					json.WriteString("version", decision.Version);
					json.WriteBoolean("restored", decision.Restored);
					json.WriteNumber("scripts", decision.ScriptCount);
					json.WriteNumber("mapped", decision.MappedScriptCount);
					json.WriteString("reason", McpText.Truncate(decision.Reason, 200));
					json.WriteBoolean("predicted", true);
					json.WriteEndObject();
				}
			}
			else
			{
				foreach (string assembly in context.Ownership.Where(p => p.Value == ScriptOwnership.UnityPackage).Select(p => p.Key).Take(items))
				{
					json.WriteStartObject();
					json.WriteString("assembly", assembly);
					json.WriteString("ownership", nameof(ScriptOwnership.UnityPackage));
					json.WriteBoolean("restored", false);
					json.WriteEndObject();
				}
			}
		}
		json.WriteEndArray();
	}

	private static void WriteScalars(Utf8JsonWriter json, string propertyName, JsonElement source, int maxListItems)
	{
		json.WriteStartObject(propertyName);
		foreach (JsonProperty property in source.EnumerateObject())
		{
			switch (property.Value.ValueKind)
			{
				case JsonValueKind.Array:
					json.WriteStartArray(property.Name);
					foreach (JsonElement value in property.Value.EnumerateArray().Take(maxListItems))
					{
						value.WriteTo(json);
					}
					json.WriteEndArray();
					break;
				case JsonValueKind.Object:
					json.WriteStartObject(property.Name);
					foreach (JsonProperty child in property.Value.EnumerateObject().OrderByDescending(p => p.Value.ValueKind == JsonValueKind.Number ? p.Value.GetDouble() : 0).Take(maxListItems))
					{
						json.WritePropertyName(child.Name);
						child.Value.WriteTo(json);
					}
					json.WriteEndObject();
					break;
				default:
					json.WritePropertyName(property.Name);
					property.Value.WriteTo(json);
					break;
			}
		}
		json.WriteEndObject();
	}
}
