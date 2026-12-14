using AssetRipper.GUI.Web.MCP;
using AssetRipper.GUI.Web.MCP.Tools;
using AssetRipper.Import.Logging;
using System.Text.Json;

namespace AssetRipper.GUI.Web.Tests.Mcp;

internal class McpLogCollectorTests
{
	[Test]
	[Arguments("Dependency 'sharedassets12.assets' wasn't found", "Dependency '*' wasn't found")]
	[Arguments("Failed to export \"Main Camera\" (TextureExportCollection)", "Failed to export \"*\" (TextureExportCollection)")]
	[Arguments("Loaded 1234 assets in 56 ms", "Loaded # assets in # ms")]
	[Arguments("Exporting to Unity version 2022.3.62f3", "Exporting to Unity version #.#.#")]
	[Arguments("First line 42\n   at Some.Stack.Trace()", "First line #")]
	[Arguments("Could not read MonoBehaviour structure for `Game.Door`. Reason: Script ID is invalid", "Could not read MonoBehaviour structure for `*`. Reason: Script ID is invalid")]
	public async Task MessagesAreNormalizedIntoTemplates(string message, string template)
	{
		await Assert.That(McpLogCollector.Normalize(message)).IsEqualTo(template);
	}

	[Test]
	public async Task ProgressLinesAreOnlyCounted()
	{
		McpLogCollector collector = new();
		LogMark start = collector.Mark();
		for (int i = 0; i < 100; i++)
		{
			collector.Log(LogType.Info, LogCategory.ExportProgress, $"({i}/100) Exporting 'Asset{i}'");
		}
		collector.Log(LogType.Warning, LogCategory.ExportProgress, "Failed to export 'Atlas' (TextureExportCollection)");
		collector.Log(LogType.Info, LogCategory.Import, "Finished reading files");
		LogMark end = collector.Mark();
		List<LogEntry> kept = collector.GetMessages(start.Sequence, end.Sequence, true, out bool complete);

		using (Assert.Multiple())
		{
			await Assert.That(end.Sequence - start.Sequence).IsEqualTo(102);
			await Assert.That(end.ExportProgress - start.ExportProgress).IsEqualTo(100);
			await Assert.That(end.Warnings - start.Warnings).IsEqualTo(1);
			await Assert.That(kept.Count).IsEqualTo(2).Because("progress information lines are not kept, but progress warnings are");
			await Assert.That(complete).IsTrue();
		}
	}

	[Test]
	public async Task WarningsAreGroupedByTemplate()
	{
		McpLogCollector collector = new();
		for (int i = 0; i < 53; i++)
		{
			collector.Log(LogType.Warning, LogCategory.Import, $"Dependency 'file{i}.assets' wasn't found");
		}
		collector.Log(LogType.Error, LogCategory.Export, "Export failed");
		List<TemplateSnapshot> templates = collector.GetTemplates(false);
		List<McpLogSummary.TemplateGroup> groups = McpLogSummary.Group(collector.GetMessages(0, long.MaxValue, false, out _), 2);

		using (Assert.Multiple())
		{
			await Assert.That(templates.Count).IsEqualTo(2);
			await Assert.That(templates[0].Count).IsEqualTo(53);
			await Assert.That(templates[0].Template).IsEqualTo("Dependency '*' wasn't found");
			await Assert.That(groups[0].Count).IsEqualTo(53);
			await Assert.That(groups[0].Samples.Count).IsEqualTo(2);
		}
	}

	[Test]
	public async Task BuffersAndTemplatesAreBounded()
	{
		McpLogCollector collector = new();
		int messages = McpLogCollector.MaxProblemMessages + 100;
		for (int i = 0; i < messages; i++)
		{
			// Every message has its own template, so the template table fills up too.
			collector.Log(LogType.Warning, LogCategory.Import, $"Unique warning {Letters(i)}");
		}
		List<LogEntry> kept = collector.GetMessages(0, long.MaxValue, false, out bool complete);

		using (Assert.Multiple())
		{
			await Assert.That(kept.Count).IsEqualTo(McpLogCollector.MaxProblemMessages);
			await Assert.That(complete).IsFalse();
			await Assert.That(collector.GetTemplates(false).Count).IsEqualTo(McpLogCollector.MaxTemplates);
			await Assert.That(collector.OverflowTemplates).IsEqualTo(messages - McpLogCollector.MaxTemplates);
		}
	}

	[Test]
	public async Task LongMessagesAreCutWhenKept()
	{
		McpLogCollector collector = new();
		collector.Log(LogType.Error, LogCategory.General, new string('e', 5000));
		LogEntry entry = collector.GetMessages(0, long.MaxValue, false, out _).Single();

		await Assert.That(entry.Text.Length < 1100).IsTrue();
	}

	[Test]
	[NotInParallel(nameof(McpLogCollector))]
	public async Task LogSummaryGroupsTheMessagesSinceASequence()
	{
		McpLogCollector collector = McpLogCollector.Shared;
		long since = collector.Mark().Sequence;
		for (int i = 0; i < 12; i++)
		{
			collector.Log(LogType.Warning, LogCategory.Import, $"Could not read MonoBehaviour structure for `Script{Letters(i)}`. Reason: Script ID is invalid");
		}
		collector.Log(LogType.Error, LogCategory.Export, "Failed to export 'Atlas' (TextureExportCollection)");
		JsonElement summary = McpResult.Json(LogTools.LogSummary(scope: $"since:{since}"));
		JsonElement messages = McpResult.Json(LogTools.LogSummary(scope: $"since:{since}", mode: "messages", minLevel: "error"));

		using (Assert.Multiple())
		{
			await Assert.That(summary.GetProperty("matched").GetInt32()).IsEqualTo(13);
			await Assert.That(summary.GetProperty("templateCount").GetInt32()).IsEqualTo(2);
			await Assert.That(summary.GetProperty("templates")[0].GetProperty("count").GetInt32()).IsEqualTo(12);
			await Assert.That(summary.GetProperty("byLevel").GetProperty("warning").GetInt32()).IsEqualTo(12);
			await Assert.That(messages.GetProperty("messages").GetArrayLength()).IsEqualTo(1);
			await Assert.That(messages.GetProperty("messages")[0].GetProperty("text").GetString()).StartsWith("Failed to export");
		}
	}

	[Test]
	public async Task UnknownScopeIsRejected()
	{
		await Assert.That(McpResult.ErrorCode(LogTools.LogSummary(scope: "yesterday"))).IsEqualTo("InvalidArgument");
	}

	private static string Letters(int value)
	{
		// Templates replace digits, so unique templates need letters.
		char[] letters = new char[4];
		for (int i = 0; i < letters.Length; i++)
		{
			letters[i] = (char)('a' + (value % 26));
			value /= 26;
		}
		return new string(letters);
	}
}
