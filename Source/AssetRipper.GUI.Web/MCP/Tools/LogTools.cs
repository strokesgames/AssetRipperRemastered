using AssetRipper.Import.Logging;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using System.ComponentModel;
using System.Globalization;
using System.Text.Json;
using Math = System.Math;

namespace AssetRipper.GUI.Web.MCP.Tools;

/// <summary>
/// The <c>log_summary</c> tool: counts and message templates of the log, for all of it or for one job.
/// </summary>
/// <remarks>
/// A large export logs tens of thousands of lines, nearly all export progress. The summary groups the rest into
/// templates, so a few kilobytes describe what a megabyte of log says. Raw messages are only returned when asked for.
/// </remarks>
[McpServerToolType]
internal sealed class LogTools
{
	[McpServerTool(Name = "log_summary", ReadOnly = true, OpenWorld = false)]
	[Description("Log counts and messages grouped into templates (numbers #, quoted text *), for all, lastLoad, lastExport, job:<id> or since:<seq>. mode=messages pages raw lines.")]
	public static CallToolResult LogSummary(
		[Description("all, lastLoad, lastExport, job:<id> or since:<seq>.")] string scope = "all",
		[Description("info, warning or error.")] string minLevel = "warning",
		[Description("Only this category, e.g. Import, Export, ExportProgress.")] string? category = null,
		[Description("Only messages containing this text.")] string? contains = null,
		[Description("summary or messages.")] string mode = "summary",
		[Description("Templates to list, 1-200.")] int top = 20,
		[Description("Samples per template, 0-5.")] int samples = 1,
		[Description("Messages to skip (messages mode).")] int offset = 0,
		[Description("Messages per page, 1-500 (messages mode).")] int limit = 50,
		int maxBytes = McpResponse.DefaultMaxBytes)
	{
		return McpResults.Run("log_summary", () =>
		{
			McpLogCollector collector = McpLogCollector.Shared;
			LogType levelFilter = minLevel switch
			{
				"info" => LogType.Info,
				"warning" => LogType.Warning,
				"error" => LogType.Error,
				_ => throw McpToolException.Invalid($"Unknown level '{minLevel}'.", "Use info, warning or error."),
			};
			if (mode is not ("summary" or "messages"))
			{
				throw McpToolException.Invalid($"Unknown mode '{mode}'.", "Use summary or messages.");
			}
			LogCategory? categoryFilter = null;
			if (!string.IsNullOrEmpty(category))
			{
				categoryFilter = Enum.GetValues<LogCategory>().FirstOrDefault(c => string.Equals(c.ToString(), category, StringComparison.OrdinalIgnoreCase), (LogCategory)(-1));
				if ((int)categoryFilter.Value < 0)
				{
					throw McpToolException.Invalid($"Unknown category '{category}'.", $"Use one of: {string.Join(", ", Enum.GetNames<LogCategory>())}.");
				}
			}
			(LogMark start, LogMark end) = ResolveScope(scope);
			bool includeInfo = levelFilter == LogType.Info;
			List<LogEntry> messages = collector.GetMessages(start.Sequence, end.Sequence, includeInfo, out bool complete)
				.Where(e => Matches(e.Level, levelFilter) && (categoryFilter is null || e.Category == categoryFilter) && McpText.ContainsIgnoreCase(e.Text, contains))
				.ToList();

			McpResponse response = new(maxBytes);
			Utf8JsonWriter json = response.Json;
			json.WriteStartObject();
			json.WriteString("scope", scope);
			json.WriteNumber("fromSeq", start.Sequence);
			json.WriteNumber("toSeq", end.Sequence);
			json.WriteNumber("lines", end.Sequence - start.Sequence);
			if (scope.StartsWith("since:", StringComparison.Ordinal))
			{
				// Only the start sequence is known, so the level counts come from the kept messages.
				List<LogEntry> kept = collector.GetMessages(start.Sequence, end.Sequence, true, out _);
				json.WriteStartObject("byLevel");
				json.WriteNumber("info", kept.Count(e => e.Level == LogType.Info));
				json.WriteNumber("warning", kept.Count(e => e.Level == LogType.Warning));
				json.WriteNumber("error", kept.Count(e => e.Level == LogType.Error));
				json.WriteEndObject();
			}
			else
			{
				json.WriteNumber("exportProgressLines", end.ExportProgress - start.ExportProgress);
				json.WriteStartObject("byLevel");
				json.WriteNumber("info", end.Info - start.Info);
				json.WriteNumber("warning", end.Warnings - start.Warnings);
				json.WriteNumber("error", end.Errors - start.Errors);
				json.WriteEndObject();
			}
			if (!collector.IsRegistered)
			{
				json.WriteString("note", "The log collector is not registered, so no messages were captured.");
			}
			json.WriteBoolean("complete", complete);
			json.WriteNumber("matched", messages.Count);

			json.WriteStartArray("byCategory");
			foreach (IGrouping<LogCategory, LogEntry> group in messages.GroupBy(e => e.Category).OrderByDescending(g => g.Count()).Take(10))
			{
				json.WriteStartObject();
				json.WriteString("category", group.Key.ToString());
				json.WriteNumber("count", group.Count());
				json.WriteEndObject();
			}
			json.WriteEndArray();

			bool truncated = false;
			if (mode == "summary")
			{
				List<McpLogSummary.TemplateGroup> groups = McpLogSummary.Group(messages, Math.Clamp(samples, 0, 5));
				json.WriteNumber("templateCount", groups.Count);
				json.WriteStartArray("templates");
				int written = 0;
				foreach (McpLogSummary.TemplateGroup group in groups.Take(Math.Clamp(top, 1, 200)))
				{
					byte[] item = McpResponse.Build(w => group.Write(w, 300));
					if (!response.Fits(item.Length))
					{
						break;
					}
					response.WriteRaw(item);
					written++;
				}
				json.WriteEndArray();
				truncated = written < groups.Count;
			}
			else
			{
				int skip = Math.Max(0, offset);
				int pageSize = Math.Clamp(limit, 1, 500);
				json.WriteStartArray("messages");
				int written = 0;
				foreach (LogEntry entry in messages.Skip(skip).Take(pageSize))
				{
					byte[] item = McpResponse.Build(w =>
					{
						w.WriteStartObject();
						w.WriteNumber("seq", entry.Sequence);
						w.WriteString("level", entry.Level.ToString());
						w.WriteString("category", entry.Category.ToString());
						w.WriteString("text", McpText.Truncate(entry.Text, McpText.DefaultMaxChars));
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
				json.WriteNumber("offset", skip);
				json.WriteNumber("returned", written);
				truncated = skip + written < messages.Count;
				if (truncated)
				{
					json.WriteNumber("nextOffset", skip + written);
				}
			}
			json.WriteBoolean("truncated", truncated);
			json.WriteNumber("nextSeq", end.Sequence);
			json.WriteEndObject();
			return response.ToResult();
		});
	}

	private static bool Matches(LogType level, LogType minimum) => minimum switch
	{
		LogType.Error => level == LogType.Error,
		LogType.Warning => level is LogType.Warning or LogType.Error,
		_ => level is LogType.Info or LogType.Warning or LogType.Error,
	};

	private static (LogMark Start, LogMark End) ResolveScope(string scope)
	{
		LogMark now = McpLogCollector.Shared.Mark();
		if (scope == "all")
		{
			return (default, now);
		}
		if (scope == "lastLoad")
		{
			McpJob job = McpJobs.LastLoad() ?? throw new McpToolException(McpErrorCode.NotFound, "No load was started through MCP.", "Use scope=all.");
			return (job.StartMark, job.EndMark ?? now);
		}
		if (scope == "lastExport")
		{
			McpJob job = McpJobs.LastExport() ?? throw new McpToolException(McpErrorCode.NotFound, "No export was started through MCP.", "Use scope=all.");
			return (job.StartMark, job.EndMark ?? now);
		}
		if (scope.StartsWith("job:", StringComparison.Ordinal))
		{
			McpJob job = McpJobs.Find(scope[4..]) ?? throw new McpToolException(McpErrorCode.NotFound, $"No job has the id '{scope[4..]}'.");
			return (job.StartMark, job.EndMark ?? now);
		}
		if (scope.StartsWith("since:", StringComparison.Ordinal) && long.TryParse(scope.AsSpan(6), NumberStyles.Integer, CultureInfo.InvariantCulture, out long sequence))
		{
			// Only the sequence is known for the start, so the level counts cover the kept messages.
			return (new LogMark(Math.Clamp(sequence, 0, now.Sequence), now.Info, now.Warnings, now.Errors, now.ExportProgress), now);
		}
		throw McpToolException.Invalid($"Unknown scope '{scope}'.", "Use all, lastLoad, lastExport, job:<id> or since:<seq>.");
	}
}
