using AssetRipper.GUI.Web.Pages.AndroidImport;
using AssetRipper.Import.Logging;
using AssetRipper.Import.Platforms.Android;
using AssetRipper.IO.Files;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using System.ComponentModel;
using System.Text.Json;
using Math = System.Math;

namespace AssetRipper.GUI.Web.MCP.Tools;

/// <summary>
/// The tools that load, check, reset and summarize the game: <c>game_load</c>, <c>android_check</c>,
/// <c>game_reset</c> and <c>game_summary</c>.
/// </summary>
/// <remarks>
/// Loading runs as a job, so a call returns after at most <c>waitSeconds</c> even for games that take minutes to load.
/// Unlike <c>POST /LoadFile</c>, failures are reported, and APK and OBB files go through the same validation and pairing
/// as <c>POST /Android/Load</c>.
/// </remarks>
[McpServerToolType]
internal sealed class GameTools
{
	/// <summary>
	/// The longest a tool call waits for a job.
	/// </summary>
	public const int MaxWaitSeconds = 110;

	private static readonly string[] PackageExtensions = [".apk", ".xapk", ".aab"];

	/// <summary>
	/// Loads the given paths into <see cref="GameFileLoader"/>. Tests replace it with an in-memory loader.
	/// </summary>
	internal static Action<IReadOnlyList<string>> Loader { get; set; } = LoadIntoGameFileLoader;

	[McpServerTool(Name = "game_load", ReadOnly = false, Idempotent = false, Destructive = false, OpenWorld = false)]
	[Description("Load game files or folders, or an APK with OBBs, as a job. Waits up to waitSeconds, then returns the summary or state=Loading (poll job_wait). Replaces the loaded game.")]
	public static Task<CallToolResult> GameLoad(
		[Description("Files or folders of one game.")] string[]? paths = null,
		[Description("An APK to load with its OBBs, instead of paths.")] string? apk = null,
		[Description("Main and patch OBBs for apk, any order.")] string[]? obbs = null,
		[Description("Load APK/XAPK/AAB files found in a folder instead of the folder.")] bool expandPackages = true,
		[Description("Seconds to wait, 0-110.")] int waitSeconds = 45,
		CancellationToken cancellationToken = default)
	{
		return McpResults.RunAsync("game_load", async () =>
		{
			McpJobs.ThrowIfBusy();
			bool hasPaths = paths is { Length: > 0 };
			bool hasApk = !string.IsNullOrWhiteSpace(apk);
			if (hasPaths == hasApk)
			{
				throw McpToolException.Invalid("Give either paths or apk.", "Use paths for files and folders, or apk (with optional obbs) for an Android game.");
			}

			IReadOnlyList<string> loadOrder;
			byte[]? android = null;
			if (hasApk)
			{
				ApkObbPairingResult pairing = ApkObbPairing.Validate(apk, obbs ?? [], LocalFileSystem.Instance);
				android = WriteAndroidSummary(pairing);
				LogIssues(pairing, pairing.CanLoad ? "Android import" : "Android import refused");
				if (!pairing.CanLoad)
				{
					McpResponse refused = new();
					refused.Json.WriteStartObject();
					refused.Json.WriteStartObject("error");
					refused.Json.WriteString("code", nameof(McpErrorCode.Refused));
					refused.Json.WriteString("message", "The APK and OBB files cannot be loaded together.");
					refused.Json.WriteString("hint", "Fix the files with error status; android_check shows the full report.");
					refused.Json.WriteEndObject();
					refused.Json.WritePropertyName("android");
					refused.WriteRaw(android);
					refused.Json.WriteEndObject();
					CallToolResult result = refused.ToResult();
					result.IsError = true;
					return result;
				}
				loadOrder = pairing.GetLoadOrder();
			}
			else
			{
				loadOrder = ExpandPaths(paths!, expandPackages);
			}

			McpJob job = McpJobs.StartLoad(loadOrder, Loader, android);
			await WaitAsync(job.Completion, waitSeconds, cancellationToken);
			return WriteLoadResult(job, McpResponse.DefaultMaxBytes);
		});
	}

	[McpServerTool(Name = "android_check", ReadOnly = true, OpenWorld = false)]
	[Description("Validate an APK and its OBBs without loading: roles, package names, versions, issue codes and load order.")]
	public static CallToolResult AndroidCheck(
		[Description("The APK file.")] string apk,
		[Description("Main and patch OBB files, any order.")] string[]? obbs = null)
	{
		return McpResults.Run("android_check", () =>
		{
			if (string.IsNullOrWhiteSpace(apk))
			{
				throw McpToolException.Invalid("An APK path is required.");
			}
			ApkObbPairingResult pairing = ApkObbPairing.Validate(apk, obbs ?? [], LocalFileSystem.Instance);
			AndroidImportReport report = AndroidImportReportFactory.Create(pairing);
			return McpResults.Text(JsonSerializer.Serialize(report, AppJsonSerializerContext.Default.AndroidImportReport));
		});
	}

	[McpServerTool(Name = "game_reset", ReadOnly = false, Idempotent = true, Destructive = false, OpenWorld = false)]
	[Description("Unload the game and free its memory.")]
	public static CallToolResult GameReset()
	{
		return McpResults.Run("game_reset", static () =>
		{
			McpJobs.ThrowIfBusy();
			bool unloaded = McpGame.Current is not null;
			McpGame.TestOverride = null;
			GameFileLoader.Reset();
			McpResponse response = new();
			response.Json.WriteStartObject();
			response.Json.WriteBoolean("unloaded", unloaded);
			response.Json.WriteEndObject();
			return response.ToResult();
		});
	}

	[McpServerTool(Name = "game_summary", ReadOnly = true, OpenWorld = false)]
	[Description("Name, Unity version, platform, backend, counts (assets, scenes, scripts, failed and unreadable), top classes and scenes.")]
	public static CallToolResult GameSummary(
		[Description("Classes to list, 0-100.")] int topClasses = 15,
		int maxBytes = McpResponse.DefaultMaxBytes)
	{
		return McpResults.Run("game_summary", () =>
		{
			McpGameCache cache = McpGame.Require();
			McpResponse response = new(maxBytes);
			response.Json.WriteStartObject();
			McpGameSummary.WriteFields(response.Json, cache, Math.Clamp(topClasses, 0, 100), 20);
			LogMark now = McpLogCollector.Shared.Mark();
			response.Json.WriteStartObject("log");
			response.Json.WriteNumber("warnings", now.Warnings);
			response.Json.WriteNumber("errors", now.Errors);
			response.Json.WriteEndObject();
			response.Json.WriteNumber("statsMs", cache.Stats.BuildMilliseconds);
			response.Json.WriteEndObject();
			return response.ToResult();
		});
	}

	/// <summary>
	/// Writes the result of a load job: its state, and the game summary once it is loaded.
	/// </summary>
	internal static CallToolResult WriteLoadResult(McpJob job, int maxBytes)
	{
		McpJobSnapshot snapshot = job.GetSnapshot();
		McpResponse response = new(maxBytes);
		Utf8JsonWriter json = response.Json;
		json.WriteStartObject();
		json.WriteString("jobId", job.Id);
		json.WriteString("state", snapshot.State);
		json.WriteNumber("elapsedMs", job.ElapsedMilliseconds);
		if (snapshot.Message is not null)
		{
			json.WriteString("message", McpText.Truncate(snapshot.Message, 600));
		}
		json.WriteStartArray("loadOrder");
		foreach (string path in job.Paths.Take(20))
		{
			json.WriteStringValue(path);
		}
		json.WriteEndArray();
		if (job.AndroidSummary is { } android)
		{
			json.WritePropertyName("android");
			response.WriteRaw(android);
		}
		if (snapshot.State == "Loaded" && McpGame.Current is { } gameData)
		{
			json.WriteStartObject("summary");
			McpGameSummary.WriteFields(json, McpGame.GetCache(gameData), 8, 10);
			json.WriteEndObject();
		}
		McpLogSummary.WriteBrief(json, "log", job.StartMark, job.EndMark, 5);
		json.WriteString("hint", snapshot.State switch
		{
			"Loading" => "Still loading; call job_wait with this jobId.",
			"Loaded" => "Next: asset_search, scene_hierarchy, script_list or export_start.",
			_ => "Check log_summary for the cause.",
		});
		json.WriteEndObject();
		CallToolResult result = response.ToResult();
		result.IsError = snapshot.State == "Failed" ? true : null;
		return result;
	}

	/// <summary>
	/// Waits for <paramref name="task"/> for at most <paramref name="seconds"/>, clamped to 0-110.
	/// </summary>
	internal static async Task WaitAsync(Task task, int seconds, CancellationToken cancellationToken)
	{
		int clamped = Math.Clamp(seconds, 0, MaxWaitSeconds);
		if (clamped > 0 && !task.IsCompleted)
		{
			await Task.WhenAny(task, Task.Delay(TimeSpan.FromSeconds(clamped), cancellationToken));
			cancellationToken.ThrowIfCancellationRequested();
		}
	}

	/// <summary>
	/// Checks the paths exist and, when <paramref name="expandPackages"/> is set, replaces each folder that directly holds
	/// APK, XAPK or AAB files with those files, because a folder load skips them.
	/// </summary>
	internal static List<string> ExpandPaths(IEnumerable<string> paths, bool expandPackages)
	{
		List<string> result = [];
		foreach (string raw in paths)
		{
			if (string.IsNullOrWhiteSpace(raw))
			{
				continue;
			}
			string path = Path.GetFullPath(raw.Trim());
			if (File.Exists(path))
			{
				result.Add(path);
			}
			else if (Directory.Exists(path))
			{
				string[] packages = expandPackages
					? Directory.EnumerateFiles(path)
						.Where(f => PackageExtensions.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase))
						.Order(StringComparer.Ordinal)
						.ToArray()
					: [];
				result.AddRange(packages.Length > 0 ? packages : [path]);
			}
			else
			{
				throw new McpToolException(McpErrorCode.NotFound, $"'{raw}' does not exist.", "Give absolute paths of files or folders.");
			}
		}
		if (result.Count == 0)
		{
			throw McpToolException.Invalid("No paths were given.");
		}
		return result;
	}

	private static void LoadIntoGameFileLoader(IReadOnlyList<string> paths)
	{
		Logger.Info(LogCategory.Import, $"MCP load: {string.Join(", ", paths.Select(p => $"'{p}'"))}");
		GameFileLoader.LoadAndProcess(paths);
		if (GameFileLoader.LoadedGameData?.GameBundle.HasAnyAssetCollections() != true)
		{
			// An empty game is not useful to inspect or export, so the state is left as clean as before the load.
			GameFileLoader.Reset();
			throw new McpToolException(McpErrorCode.Failed, "No asset collections were found in the given paths.");
		}
	}

	private static byte[] WriteAndroidSummary(ApkObbPairingResult pairing)
	{
		AndroidImportReport report = AndroidImportReportFactory.Create(pairing);
		return McpResponse.Build(json =>
		{
			json.WriteStartObject();
			json.WriteBoolean("canLoad", report.CanLoad);
			json.WriteStartArray("files");
			foreach (AndroidImportFileReport file in report.Files)
			{
				json.WriteStartObject();
				json.WriteString("fileName", file.FileName);
				json.WriteString("kind", file.Kind);
				if (file.Role is not null)
				{
					json.WriteString("role", file.Role);
				}
				json.WriteString("status", file.Status);
				if (file.Messages.Count > 0)
				{
					json.WriteStartArray("codes");
					foreach (AndroidImportMessage message in file.Messages)
					{
						json.WriteStringValue(message.Code);
					}
					json.WriteEndArray();
				}
				json.WriteEndObject();
			}
			json.WriteEndArray();
			json.WriteEndObject();
		});
	}

	private static void LogIssues(ApkObbPairingResult result, string prefix)
	{
		foreach (AndroidPackageFileReport file in result.Files)
		{
			foreach (AndroidImportIssue issue in file.Issues)
			{
				string message = $"{prefix}: '{file.Path}': {AndroidImportReportFactory.GetMessage(issue)}";
				if (issue.Severity == AndroidImportSeverity.Error)
				{
					Logger.Error(LogCategory.Import, message);
				}
				else
				{
					Logger.Warning(LogCategory.Import, message);
				}
			}
		}
	}
}
