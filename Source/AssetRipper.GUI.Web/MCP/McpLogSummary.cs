using AssetRipper.Import.Logging;
using System.Text.Json;

namespace AssetRipper.GUI.Web.MCP;

/// <summary>
/// Groups log messages into templates and writes short log summaries for tool results.
/// </summary>
internal static class McpLogSummary
{
	/// <summary>
	/// Groups messages by level, category and template, most frequent first.
	/// </summary>
	/// <param name="entries">The messages.</param>
	/// <param name="samples">The number of sample messages kept per group.</param>
	public static List<TemplateGroup> Group(IEnumerable<LogEntry> entries, int samples)
	{
		Dictionary<(LogType, LogCategory, string), TemplateGroup> groups = [];
		foreach (LogEntry entry in entries)
		{
			(LogType, LogCategory, string) key = (entry.Level, entry.Category, entry.Template);
			if (!groups.TryGetValue(key, out TemplateGroup? group))
			{
				group = new TemplateGroup(entry.Level, entry.Category, entry.Template, entry.Sequence);
				groups.Add(key, group);
			}
			group.Count++;
			group.LastSequence = entry.Sequence;
			if (group.Samples.Count < samples)
			{
				group.Samples.Add(entry.Text);
			}
		}
		return groups.Values.OrderByDescending(g => g.Count).ThenBy(g => g.FirstSequence).ToList();
	}

	/// <summary>
	/// Writes <c>{"warnings","errors","top":[...]}</c> for the messages between two marks.
	/// </summary>
	/// <param name="json">The writer.</param>
	/// <param name="propertyName">The property to write the object as.</param>
	/// <param name="start">The counters at the start of the window.</param>
	/// <param name="end">The counters at its end, or null for now.</param>
	/// <param name="top">The number of warning and error templates to list.</param>
	public static void WriteBrief(Utf8JsonWriter json, string propertyName, LogMark start, LogMark? end, int top)
	{
		LogMark until = end ?? McpLogCollector.Shared.Mark();
		json.WriteStartObject(propertyName);
		json.WriteNumber("warnings", until.Warnings - start.Warnings);
		json.WriteNumber("errors", until.Errors - start.Errors);
		if (top > 0 && until.Warnings + until.Errors > start.Warnings + start.Errors)
		{
			List<LogEntry> messages = McpLogCollector.Shared.GetMessages(start.Sequence, until.Sequence, false, out _);
			json.WriteStartArray("top");
			foreach (TemplateGroup group in Group(messages, 1).Take(top))
			{
				group.Write(json, 300);
			}
			json.WriteEndArray();
		}
		json.WriteEndObject();
	}

	/// <summary>
	/// The messages of one template.
	/// </summary>
	internal sealed class TemplateGroup
	{
		public TemplateGroup(LogType level, LogCategory category, string template, long firstSequence)
		{
			Level = level;
			Category = category;
			Template = template;
			FirstSequence = firstSequence;
		}

		public LogType Level { get; }
		public LogCategory Category { get; }
		public string Template { get; }
		public long FirstSequence { get; }
		public long LastSequence { get; set; }
		public long Count { get; set; }
		public List<string> Samples { get; } = [];

		/// <summary>
		/// Writes the group as <c>{"level","category","template","count","sample"}</c>.
		/// </summary>
		public void Write(Utf8JsonWriter json, int maxSampleChars)
		{
			json.WriteStartObject();
			json.WriteString("level", Level.ToString());
			json.WriteString("category", Category.ToString());
			json.WriteNumber("count", Count);
			json.WriteString("template", Template);
			if (Samples.Count == 1)
			{
				json.WriteString("sample", McpText.Truncate(McpText.FirstLine(Samples[0]), maxSampleChars));
			}
			else if (Samples.Count > 1)
			{
				json.WriteStartArray("samples");
				foreach (string sample in Samples)
				{
					json.WriteStringValue(McpText.Truncate(McpText.FirstLine(sample), maxSampleChars));
				}
				json.WriteEndArray();
			}
			json.WriteEndObject();
		}
	}
}
