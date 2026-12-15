using AssetRipper.Export.Configuration;
using AssetRipper.Export.UnityProjects;
using AssetRipper.Export.UnityProjects.UnityPackages;
using AssetRipper.GUI.Web.ExportJobs;
using AssetRipper.GUI.Web.Pages;
using AssetRipper.IO.Files;
using AssetRipper.Processing;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using System.ComponentModel;
using System.Formats.Tar;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Math = System.Math;

namespace AssetRipper.GUI.Web.MCP.Tools;

/// <summary>
/// The tools that run and inspect exports: <c>export_start</c>, <c>export_control</c> and <c>export_report</c>.
/// </summary>
/// <remarks>
/// <para>
/// Unlike <c>POST /Export/*</c>, <c>export_start</c> returns as soon as the export runs, never shows a dialog, and
/// refuses to replace existing content unless <c>overwrite</c> is set. Exports run on the shared export runner, so the
/// web interface shows them and they can be paused, resumed and cancelled from either side.
/// </para>
/// <para>
/// Folder exports keep using the runner's staging folder, so a cancelled export leaves the destination unchanged.
/// </para>
/// </remarks>
[McpServerToolType]
internal sealed class ExportTools
{
	private static readonly string[] ReportSections = ["files", "failures", "recovery", "shaders", "log", "package"];

	[McpServerTool(Name = "export_start", ReadOnly = false, Idempotent = false, Destructive = true, OpenWorld = false)]
	[Description("Start a Unity project, primary content or .unitypackage export as a job and return at once. Existing content is only replaced with overwrite=true. Poll with job_wait.")]
	public static CallToolResult ExportStart(
		[Description("Absolute destination folder.")] string path,
		[Description("project, primary or unitypackage.")] string kind = "project",
		[Description("Replace a non-empty folder or an existing package when the export finishes.")] bool overwrite = false,
		[Description("Export into a new timestamped subfolder of path.")] bool createSubfolder = false,
		[Description("Settings to change first, as {name: value}; see settings_get.")] Dictionary<string, JsonElement>? settings = null)
	{
		return McpResults.Run("export_start", () =>
		{
			McpGameCache cache = McpGame.Require();
			McpJobs.ThrowIfBusy();
			McpJobKind jobKind = kind switch
			{
				"project" => McpJobKind.Project,
				"primary" => McpJobKind.Primary,
				"unitypackage" => McpJobKind.UnityPackage,
				_ => throw McpToolException.Invalid($"Unknown kind '{kind}'.", "Use project, primary or unitypackage."),
			};
			if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path))
			{
				throw McpToolException.Invalid("path must be an absolute folder path.");
			}
			string destination = Path.GetFullPath(UnityPackageCommands.GetDestinationDirectory(path.Trim(), createSubfolder, DateTime.UtcNow));
			if (Path.GetFileName(Path.TrimEndingDirectorySeparator(destination)) is "Desktop" or "Documents" or "Downloads")
			{
				throw new McpToolException(McpErrorCode.Refused, $"'{destination}' is a system folder.", "Export into a subfolder, or set createSubfolder=true.");
			}

			FullConfiguration configuration = McpGame.Settings;
			McpSettingsUpdate? update = null;
			if (settings is { Count: > 0 })
			{
				McpSettingsUpdate check = McpSettingsUpdate.Validate(configuration, settings, false);
				if (check.Rejected.Count > 0)
				{
					throw McpToolException.Invalid($"Rejected settings: {string.Join("; ", check.Rejected.Select(r => $"{r.Name}: {r.Reason}"))}", "Nothing was changed or exported.");
				}
			}

			GameData gameData = cache.GameData;
			string? packagePath = null;
			if (jobKind == McpJobKind.UnityPackage)
			{
				packagePath = Path.GetFullPath(Path.Join(destination, UnityPackageExporter.GetPackageFileName(gameData)));
				if (Directory.Exists(packagePath))
				{
					throw new McpToolException(McpErrorCode.Refused, $"A folder has the package's path: '{packagePath}'.");
				}
				if (File.Exists(packagePath) && !overwrite)
				{
					throw new McpToolException(McpErrorCode.Refused, $"'{packagePath}' already exists.", "Pass overwrite=true to replace it once the new package is complete.");
				}
			}
			else if (Directory.Exists(destination) && Directory.EnumerateFileSystemEntries(destination).Any() && !overwrite)
			{
				throw new McpToolException(McpErrorCode.Refused, $"'{destination}' is not empty.", "Pass overwrite=true to replace it when the export finishes, or choose an empty folder.");
			}
			else if (File.Exists(destination))
			{
				throw new McpToolException(McpErrorCode.Refused, $"'{destination}' is a file.");
			}

			if (settings is { Count: > 0 })
			{
				update = McpSettingsUpdate.Apply(configuration, settings, false);
				update.Log();
				McpSettingsUpdate.Persist(configuration, null);
			}

			ExportHandler handler = GameFileLoader.LoadedExportHandler;
			string target = packagePath ?? destination;
			McpJob job = McpJobs.StartExport(jobKind, destination, packagePath, runner => jobKind switch
			{
				McpJobKind.Project => runner.RunAsync(destination, (control, staging) => handler.Export(gameData, staging, LocalFileSystem.Instance, control)),
				McpJobKind.Primary => runner.RunAsync(destination, (control, staging) => PrimaryContentExportJob.Export(gameData, configuration, staging, LocalFileSystem.Instance, control)),
				_ => runner.RunUnstagedAsync(target, control => UnityPackageExporter.Export(handler, gameData, target, control)),
			});

			McpResponse response = new();
			Utf8JsonWriter json = response.Json;
			json.WriteStartObject();
			json.WriteString("jobId", job.Id);
			json.WriteString("state", job.GetSnapshot().State);
			json.WriteString("kind", McpJob.KindName(jobKind));
			json.WriteString("destination", destination);
			if (packagePath is not null)
			{
				json.WriteString("packagePath", packagePath);
			}
			if (update is not null)
			{
				update.Write(json);
			}
			json.WriteString("hint", "Call job_wait with this jobId until the state is Succeeded, Failed or Cancelled.");
			json.WriteEndObject();
			return response.ToResult();
		});
	}

	[McpServerTool(Name = "export_control", ReadOnly = false, Idempotent = true, Destructive = false, OpenWorld = false)]
	[Description("Pause, resume or cancel the running export. A cancelled folder export leaves the destination unchanged. Returns the export status and whether anything changed.")]
	public static CallToolResult ControlExport(
		[Description("pause, resume or cancel.")] string action)
	{
		return McpResults.Run("export_control", () =>
		{
			ExportJobRunner runner = McpJobs.Runner;
			ExportJobStatus before = runner.GetStatus();
			ExportJobStatus after = action switch
			{
				"pause" => runner.Pause(),
				"resume" => runner.Resume(),
				"cancel" => runner.Cancel(),
				_ => throw McpToolException.Invalid($"Unknown action '{action}'.", "Use pause, resume or cancel."),
			};
			McpResponse response = new();
			Utf8JsonWriter json = response.Json;
			json.WriteStartObject();
			json.WriteString("jobId", $"e{after.Id}");
			json.WriteString("state", after.State.ToString());
			json.WriteBoolean("changed", after.State != before.State);
			if (!string.IsNullOrEmpty(after.Phase))
			{
				json.WriteString("phase", after.Phase);
			}
			json.WriteNumber("current", after.Current);
			json.WriteNumber("total", after.Total);
			if (after.Destination is not null)
			{
				json.WriteString("destination", after.Destination);
			}
			if (after.Message is not null)
			{
				json.WriteString("message", after.Message);
			}
			json.WriteEndObject();
			return response.ToResult();
		});
	}

	[McpServerTool(Name = "export_report", ReadOnly = true, OpenWorld = false)]
	[Description("Summarize an export: files by folder and extension, failed collections, script reference counts, shader decompilation totals, package entries and grouped log warnings. Defaults to the last MCP export.")]
	public static CallToolResult ExportReport(
		[Description("Export job id (e..); default: the last export started through MCP.")] string? jobId = null,
		[Description("An export folder or .unitypackage, instead of a job.")] string? path = null,
		[Description("Comma-separated: files, failures, recovery, shaders, log, package.")] string sections = "files,failures,recovery,shaders,log,package",
		[Description("Rows per list, 1-100.")] int maxItems = 10,
		int maxBytes = McpResponse.DefaultMaxBytes)
	{
		return McpResults.Run("export_report", () =>
		{
			string[] wanted = McpText.SplitList(sections);
			if (wanted.Any(s => !ReportSections.Contains(s)))
			{
				throw McpToolException.Invalid($"Unknown section in '{sections}'.", $"Use {string.Join(", ", ReportSections)}.");
			}
			McpJob? job = null;
			if (!string.IsNullOrEmpty(jobId))
			{
				job = McpJobs.Find(jobId) ?? throw new McpToolException(McpErrorCode.NotFound, $"No job has the id '{jobId}'.");
			}
			else if (string.IsNullOrEmpty(path))
			{
				job = McpJobs.LastExport() ?? throw new McpToolException(McpErrorCode.NotFound, "No export was started through MCP.", "Pass path=<export folder>.");
			}
			string? packagePath = job?.PackagePath ?? (path?.EndsWith(".unitypackage", StringComparison.OrdinalIgnoreCase) == true ? path : null);
			string destination = job?.Destination ?? (packagePath is not null ? Path.GetDirectoryName(packagePath) ?? path! : path!);
			int items = Math.Clamp(maxItems, 1, 100);

			McpResponse response = new(maxBytes);
			Utf8JsonWriter json = response.Json;
			json.WriteStartObject();
			json.WriteString("destination", destination);
			if (job is not null)
			{
				McpJobSnapshot snapshot = job.GetSnapshot();
				json.WriteString("jobId", job.Id);
				json.WriteString("kind", McpJob.KindName(job.Kind));
				json.WriteString("state", snapshot.State);
				json.WriteNumber("durationMs", job.ElapsedMilliseconds);
				if (snapshot.Message is not null)
				{
					json.WriteString("message", McpText.Truncate(snapshot.Message, 400));
				}
			}
			if (wanted.Contains("files"))
			{
				if (packagePath is null && Directory.Exists(destination))
				{
					WriteFiles(json, destination, items);
				}
				else if (packagePath is not null && File.Exists(packagePath))
				{
					json.WriteStartObject("files");
					json.WriteNumber("total", 1);
					json.WriteNumber("bytes", new FileInfo(packagePath).Length);
					json.WriteEndObject();
				}
			}
			if (wanted.Contains("failures") && job is not null)
			{
				WriteFailures(json, job, items);
			}
			if (wanted.Contains("recovery") && packagePath is null)
			{
				WriteRecoverySummary(json, destination);
			}
			if (wanted.Contains("shaders") && packagePath is null)
			{
				WriteShaderSummary(json, destination);
			}
			if (wanted.Contains("package") && packagePath is not null && File.Exists(packagePath))
			{
				WritePackage(json, packagePath, items);
			}
			if (wanted.Contains("log") && job is not null)
			{
				McpLogSummary.WriteBrief(json, "log", job.StartMark, job.EndMark, items);
			}
			if (packagePath is null)
			{
				json.WriteBoolean("pathIdMap", File.Exists(Path.Join(destination, "AuxiliaryFiles", "path_id_map.json")));
			}
			json.WriteEndObject();
			return response.ToResult();
		});
	}

	private static void WriteFiles(Utf8JsonWriter json, string destination, int items)
	{
		const int MaxFiles = 1_000_000;
		int total = 0;
		long bytes = 0;
		Dictionary<string, (int Files, long Bytes)> byFolder = new(StringComparer.OrdinalIgnoreCase);
		Dictionary<string, int> byExtension = new(StringComparer.OrdinalIgnoreCase);
		foreach (string file in Directory.EnumerateFiles(destination, "*", SearchOption.AllDirectories))
		{
			if (++total > MaxFiles)
			{
				break;
			}
			long length = new FileInfo(file).Length;
			bytes += length;
			string folder = GetReportFolder(Path.GetRelativePath(destination, file));
			(int files, long folderBytes) = byFolder.GetValueOrDefault(folder);
			byFolder[folder] = (files + 1, folderBytes + length);
			string extension = Path.GetExtension(file);
			byExtension[extension.Length == 0 ? "(none)" : extension] = byExtension.GetValueOrDefault(extension.Length == 0 ? "(none)" : extension) + 1;
		}
		json.WriteStartObject("files");
		json.WriteNumber("total", total);
		json.WriteNumber("bytes", bytes);
		json.WriteStartArray("byFolder");
		foreach ((string folder, (int files, long folderBytes)) in byFolder.OrderByDescending(p => p.Value.Files).Take(items))
		{
			json.WriteStartObject();
			json.WriteString("folder", folder);
			json.WriteNumber("files", files);
			json.WriteNumber("bytes", folderBytes);
			json.WriteEndObject();
		}
		json.WriteEndArray();
		json.WriteStartArray("byExtension");
		foreach ((string extension, int count) in byExtension.OrderByDescending(p => p.Value).Take(items))
		{
			json.WriteStartObject();
			json.WriteString("ext", extension);
			json.WriteNumber("files", count);
			json.WriteEndObject();
		}
		json.WriteEndArray();
		json.WriteEndObject();
	}

	/// <summary>
	/// The folder a file is counted under: the first folder below <c>ExportedProject/Assets</c>, or the first folder of the export.
	/// </summary>
	internal static string GetReportFolder(string relativePath)
	{
		string[] parts = relativePath.Replace('\\', '/').Split('/');
		if (parts.Length >= 4 && parts[0] == "ExportedProject" && parts[1] == "Assets")
		{
			return $"Assets/{parts[2]}";
		}
		if (parts.Length >= 3 && parts[0] == "ExportedProject")
		{
			return parts[1];
		}
		return parts.Length >= 2 ? parts[0] : "(root)";
	}

	private static void WriteFailures(Utf8JsonWriter json, McpJob job, int items)
	{
		LogMark end = job.EndMark ?? McpLogCollector.Shared.Mark();
		List<LogEntry> failures = McpLogCollector.Shared.GetMessages(job.StartMark.Sequence, end.Sequence, false, out bool complete)
			.Where(e => e.Text.StartsWith("Failed to export", StringComparison.Ordinal) || e.Text.StartsWith("Unable to export asset", StringComparison.Ordinal))
			.ToList();
		json.WriteStartObject("failedCollections");
		json.WriteNumber("total", failures.Count);
		if (!complete)
		{
			json.WriteBoolean("partial", true);
		}
		json.WriteStartArray("items");
		foreach (LogEntry entry in failures.Take(items))
		{
			json.WriteStringValue(McpText.Truncate(McpText.FirstLine(entry.Text), 240));
		}
		json.WriteEndArray();
		json.WriteEndObject();
	}

	private static void WriteRecoverySummary(Utf8JsonWriter json, string destination)
	{
		string reportPath = RecoveryReportFile.GetJsonPath(destination);
		json.WriteStartObject("recovery");
		json.WriteBoolean("present", File.Exists(reportPath));
		if (RecoveryReportFile.TryRead(destination) is { } report)
		{
			JsonElement root = report.RootElement;
			if (root.TryGetProperty("references", out JsonElement references))
			{
				json.WritePropertyName("references");
				references.WriteTo(json);
			}
			if (root.TryGetProperty("packages", out JsonElement packages) && packages.ValueKind == JsonValueKind.Array)
			{
				json.WriteNumber("packages", packages.GetArrayLength());
				json.WriteNumber("packagesRestored", packages.EnumerateArray().Count(p => p.TryGetProperty("restored", out JsonElement restored) && restored.ValueKind == JsonValueKind.True));
			}
			if (root.TryGetProperty("decompilerErrorCount", out JsonElement errors))
			{
				json.WriteNumber("decompilerErrors", errors.GetInt32());
			}
			report.Dispose();
		}
		json.WriteEndObject();
	}

	private static void WriteShaderSummary(Utf8JsonWriter json, string destination)
	{
		json.WriteStartObject("shaders");
		using (JsonDocument? report = ShaderReportFile.TryRead(destination))
		{
			json.WriteBoolean("present", report is not null);
			if (report is not null)
			{
				ShaderReportFile.WriteSummary(json, report.RootElement, 3);
				json.WriteString("details", "shader_report lists every shader.");
			}
		}
		json.WriteEndObject();
	}

	private static void WritePackage(Utf8JsonWriter json, string packagePath, int items)
	{
		int entries = 0;
		HashSet<string> guids = new(StringComparer.Ordinal);
		Dictionary<string, int> byFolder = new(StringComparer.Ordinal);
		using (FileStream file = File.OpenRead(packagePath))
		using (GZipStream gzip = new(file, CompressionMode.Decompress))
		using (TarReader reader = new(gzip))
		{
			while (reader.GetNextEntry() is { } entry)
			{
				entries++;
				string name = entry.Name.Replace('\\', '/');
				int slash = name.IndexOf('/');
				if (slash > 0)
				{
					guids.Add(name[..slash]);
				}
				if (name.EndsWith("/pathname", StringComparison.Ordinal) && entry.DataStream is { } data)
				{
					using StreamReader text = new(data, Encoding.UTF8);
					string pathname = McpText.FirstLine(text.ReadToEnd());
					string[] parts = pathname.Split('/');
					string folder = parts.Length >= 3 ? $"{parts[0]}/{parts[1]}" : parts[0];
					byFolder[folder] = byFolder.GetValueOrDefault(folder) + 1;
				}
			}
		}
		json.WriteStartObject("package");
		json.WriteString("path", packagePath);
		json.WriteNumber("bytes", new FileInfo(packagePath).Length);
		json.WriteNumber("entries", entries);
		json.WriteNumber("assets", guids.Count);
		json.WriteStartArray("byFolder");
		foreach ((string folder, int count) in byFolder.OrderByDescending(p => p.Value).Take(items))
		{
			json.WriteStartObject();
			json.WriteString("folder", folder);
			json.WriteNumber("assets", count);
			json.WriteEndObject();
		}
		json.WriteEndArray();
		json.WriteEndObject();
	}
}
