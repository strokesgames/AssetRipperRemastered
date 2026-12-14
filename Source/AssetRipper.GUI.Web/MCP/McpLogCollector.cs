using AssetRipper.Import.Logging;
using System.Text;
using Math = System.Math;

namespace AssetRipper.GUI.Web.MCP;

/// <summary>
/// A bounded in-memory log sink that counts every log line, groups messages into templates and keeps the most recent
/// messages, so tools can summarize a log without reading it.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="Logger"/> calls every sink under one global lock, so <see cref="Log"/> does a small, bounded amount of work:
/// counters, one template lookup and one ring buffer write. Export progress lines are only counted, because they are
/// most of a large export's log and carry no information a summary needs.
/// </para>
/// <para>
/// Templates replace quoted text with <c>*</c> and runs of digits with <c>#</c>, so messages that differ only in names
/// and numbers are counted together. Both the template table and the message buffers are capped.
/// </para>
/// </remarks>
internal sealed class McpLogCollector : ILogger
{
	/// <summary>
	/// The most warnings and errors kept.
	/// </summary>
	public const int MaxProblemMessages = 5000;

	/// <summary>
	/// The most information messages kept.
	/// </summary>
	public const int MaxInfoMessages = 2000;

	/// <summary>
	/// The most distinct templates counted per level group; further templates are counted as overflow.
	/// </summary>
	public const int MaxTemplates = 2000;

	/// <summary>
	/// The longest message text kept.
	/// </summary>
	public const int MaxStoredChars = 1000;

	private const int MaxTemplateChars = 200;

	private readonly Lock gate = new();
	private readonly Ring problems = new(MaxProblemMessages);
	private readonly Ring infos = new(MaxInfoMessages);
	private readonly Dictionary<(LogType, LogCategory, string), TemplateStats> problemTemplates = [];
	private readonly Dictionary<(LogType, LogCategory, string), TemplateStats> infoTemplates = [];
	private readonly long[] levelCounts = new long[Enum.GetValues<LogType>().Length];
	private readonly Dictionary<LogCategory, long> categoryCounts = [];
	private long sequence;
	private long exportProgressLines;
	private long overflowTemplates;
	private bool registered;

	/// <summary>
	/// The collector registered with <see cref="Logger"/> when the Remastered MCP tools are enabled.
	/// </summary>
	public static McpLogCollector Shared { get; } = new();

	/// <summary>
	/// True once <see cref="Register"/> has added this collector to <see cref="Logger"/>.
	/// </summary>
	public bool IsRegistered
	{
		get
		{
			lock (gate)
			{
				return registered;
			}
		}
	}

	/// <summary>
	/// Adds this collector to <see cref="Logger"/> once.
	/// </summary>
	/// <remarks>
	/// Call it during startup, before other threads log: <see cref="Logger.Add(ILogger)"/> is not synchronized.
	/// </remarks>
	public void Register()
	{
		lock (gate)
		{
			if (registered)
			{
				return;
			}
			registered = true;
		}
		Logger.Add(this);
	}

	/// <inheritdoc/>
	public void Log(LogType type, LogCategory category, string message)
	{
		lock (gate)
		{
			sequence++;
			int level = (int)type;
			if (level >= 0 && level < levelCounts.Length)
			{
				levelCounts[level]++;
			}
			categoryCounts[category] = categoryCounts.GetValueOrDefault(category) + 1;
			bool problem = type is LogType.Warning or LogType.Error;
			if (!problem && category == LogCategory.ExportProgress)
			{
				exportProgressLines++;
				return;
			}
			if (!problem && type != LogType.Info)
			{
				return;
			}

			string template = Normalize(message);
			Dictionary<(LogType, LogCategory, string), TemplateStats> table = problem ? problemTemplates : infoTemplates;
			(LogType, LogCategory, string) key = (type, category, template);
			if (table.TryGetValue(key, out TemplateStats? stats))
			{
				stats.Count++;
				stats.LastSequence = sequence;
				template = stats.Template;
			}
			else if (table.Count < MaxTemplates)
			{
				table.Add(key, new TemplateStats(type, category, template, McpText.Truncate(message, MaxStoredChars), sequence));
			}
			else
			{
				overflowTemplates++;
			}
			(problem ? problems : infos).Add(new LogEntry(sequence, type, category, McpText.Truncate(message, MaxStoredChars), template));
		}
	}

	/// <inheritdoc/>
	public void BlankLine(int numLines)
	{
	}

	/// <summary>
	/// The counters at this moment, to measure what a job logged between two marks.
	/// </summary>
	public LogMark Mark()
	{
		lock (gate)
		{
			return new LogMark(sequence, levelCounts[(int)LogType.Info], levelCounts[(int)LogType.Warning], levelCounts[(int)LogType.Error], exportProgressLines);
		}
	}

	/// <summary>
	/// The number of messages per category since startup.
	/// </summary>
	public Dictionary<LogCategory, long> GetCategoryCounts()
	{
		lock (gate)
		{
			return new Dictionary<LogCategory, long>(categoryCounts);
		}
	}

	/// <summary>
	/// The number of templates that were not counted because the template table was full.
	/// </summary>
	public long OverflowTemplates
	{
		get
		{
			lock (gate)
			{
				return overflowTemplates;
			}
		}
	}

	/// <summary>
	/// The kept messages with a sequence number in (<paramref name="afterSequence"/>, <paramref name="untilSequence"/>],
	/// oldest first.
	/// </summary>
	/// <param name="afterSequence">Messages after this sequence number.</param>
	/// <param name="untilSequence">Messages up to this sequence number.</param>
	/// <param name="includeInfo">True to include information messages as well as warnings and errors.</param>
	/// <param name="complete">False if older messages of the range were already dropped from the buffers.</param>
	public List<LogEntry> GetMessages(long afterSequence, long untilSequence, bool includeInfo, out bool complete)
	{
		lock (gate)
		{
			List<LogEntry> result = [];
			complete = problems.Covers(afterSequence) && (!includeInfo || infos.Covers(afterSequence));
			problems.CopyRange(afterSequence, untilSequence, result);
			if (includeInfo)
			{
				infos.CopyRange(afterSequence, untilSequence, result);
				result.Sort(static (a, b) => a.Sequence.CompareTo(b.Sequence));
			}
			return result;
		}
	}

	/// <summary>
	/// The templates counted since startup, most frequent first.
	/// </summary>
	/// <param name="includeInfo">True to include the templates of information messages.</param>
	public List<TemplateSnapshot> GetTemplates(bool includeInfo)
	{
		lock (gate)
		{
			IEnumerable<TemplateStats> all = includeInfo ? problemTemplates.Values.Concat(infoTemplates.Values) : problemTemplates.Values;
			return all
				.Select(t => new TemplateSnapshot(t.Level, t.Category, t.Template, t.Count, t.FirstSample, t.FirstSequence, t.LastSequence))
				.OrderByDescending(t => t.Count)
				.ThenBy(t => t.FirstSequence)
				.ToList();
		}
	}

	/// <summary>
	/// Turns a message into its template: the first line, with quoted text replaced by <c>*</c> and every word that
	/// contains a digit replaced by <c>#</c>.
	/// </summary>
	public static string Normalize(string message)
	{
		ReadOnlySpan<char> line = McpText.FirstLine(message).AsSpan();
		StringBuilder builder = new(Math.Min(line.Length, MaxTemplateChars));
		int i = 0;
		while (i < line.Length && builder.Length < MaxTemplateChars)
		{
			char c = line[i];
			if (c is '\'' or '"' or '`')
			{
				int close = line[(i + 1)..].IndexOf(c);
				if (close >= 0)
				{
					builder.Append(c).Append('*').Append(c);
					i += close + 2;
					continue;
				}
			}
			if (char.IsLetterOrDigit(c) || c == '_')
			{
				int start = i;
				bool hasDigit = false;
				while (i < line.Length && (char.IsLetterOrDigit(line[i]) || line[i] == '_'))
				{
					hasDigit |= char.IsAsciiDigit(line[i]);
					i++;
				}
				if (hasDigit)
				{
					builder.Append('#');
				}
				else
				{
					builder.Append(line[start..i]);
				}
				continue;
			}
			builder.Append(c);
			i++;
		}
		return builder.ToString();
	}

	/// <summary>
	/// Clears everything, for tests.
	/// </summary>
	internal void Clear()
	{
		lock (gate)
		{
			problems.Clear();
			infos.Clear();
			problemTemplates.Clear();
			infoTemplates.Clear();
			Array.Clear(levelCounts);
			categoryCounts.Clear();
			exportProgressLines = 0;
			overflowTemplates = 0;
		}
	}

	private sealed class TemplateStats
	{
		public TemplateStats(LogType level, LogCategory category, string template, string firstSample, long sequence)
		{
			Level = level;
			Category = category;
			Template = template;
			FirstSample = firstSample;
			FirstSequence = sequence;
			LastSequence = sequence;
			Count = 1;
		}

		public LogType Level { get; }
		public LogCategory Category { get; }
		public string Template { get; }
		public string FirstSample { get; }
		public long FirstSequence { get; }
		public long LastSequence { get; set; }
		public long Count { get; set; }
	}

	/// <summary>
	/// A fixed-size buffer of the most recent messages.
	/// </summary>
	private sealed class Ring
	{
		private readonly LogEntry[] entries;
		private int start;
		private int count;
		private long droppedUntil;

		public Ring(int capacity)
		{
			entries = new LogEntry[capacity];
		}

		public void Add(LogEntry entry)
		{
			if (count < entries.Length)
			{
				entries[(start + count) % entries.Length] = entry;
				count++;
			}
			else
			{
				droppedUntil = entries[start].Sequence;
				entries[start] = entry;
				start = (start + 1) % entries.Length;
			}
		}

		public bool Covers(long afterSequence) => droppedUntil <= afterSequence;

		public void CopyRange(long afterSequence, long untilSequence, List<LogEntry> result)
		{
			for (int i = 0; i < count; i++)
			{
				LogEntry entry = entries[(start + i) % entries.Length];
				if (entry.Sequence > afterSequence && entry.Sequence <= untilSequence)
				{
					result.Add(entry);
				}
			}
		}

		public void Clear()
		{
			Array.Clear(entries);
			start = 0;
			count = 0;
			droppedUntil = 0;
		}
	}
}

/// <summary>
/// One kept log message.
/// </summary>
/// <param name="Sequence">The message's position in the log, starting at 1.</param>
/// <param name="Level">The level.</param>
/// <param name="Category">The category.</param>
/// <param name="Text">The message, cut to <see cref="McpLogCollector.MaxStoredChars"/>.</param>
/// <param name="Template">The message's template.</param>
internal readonly record struct LogEntry(long Sequence, LogType Level, LogCategory Category, string Text, string Template);

/// <summary>
/// The log counters at one moment.
/// </summary>
/// <param name="Sequence">The number of log lines so far.</param>
/// <param name="Info">Information lines so far, including export progress.</param>
/// <param name="Warnings">Warnings so far.</param>
/// <param name="Errors">Errors so far.</param>
/// <param name="ExportProgress">Export progress information lines so far.</param>
internal readonly record struct LogMark(long Sequence, long Info, long Warnings, long Errors, long ExportProgress);

/// <summary>
/// A template and how often it was logged.
/// </summary>
internal readonly record struct TemplateSnapshot(LogType Level, LogCategory Category, string Template, long Count, string FirstSample, long FirstSequence, long LastSequence);
