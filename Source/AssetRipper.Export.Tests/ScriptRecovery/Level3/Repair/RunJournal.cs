using AssetRipper.Export.Tests.ScriptRecovery.Level3.Execution;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Repair;

/// <summary>
/// Remembers what the runs of a method said, and which method ended the process.
/// </summary>
/// <remarks>
/// The code of a game can end the process in ways that nothing can catch. The next start then finds a method that has begun and never
/// ended, leaves it out and goes on behind it. The same happens to a method that hangs in code of the runtime, where nothing can stop it:
/// after <see cref="TimeLimit"/> the journal ends the process itself. A difference can come from a method that another one calls, so it always has to be found
/// again.
/// </remarks>
internal sealed class RunJournal : IDisposable
{
	private const string Begin = "begin";

	/// <summary>
	/// The time after which a method hangs. All its runs normally take a few seconds.
	/// </summary>
	public static readonly TimeSpan TimeLimit = TimeSpan.FromSeconds(45);

	private readonly Dictionary<string, (ExecutionVerdict Verdict, string Note)> known = new(StringComparer.Ordinal);
	private readonly StreamWriter writer;
	private readonly Timer? watch;

	/// <param name="path">The file. It is created if it does not exist.</param>
	/// <param name="endProcess">What to do if a method hangs, or null if nobody watches.</param>
	public RunJournal(string path, Action<string>? endProcess = null)
	{
		if (File.Exists(path))
		{
			foreach (string[] parts in File.ReadLines(path).Select(l => l.Split('\t', 3)).Where(p => p.Length == 3))
			{
				if (parts[1] == Begin)
				{
					known[parts[0]] = (ExecutionVerdict.NeverFinished, "it ended the process");
				}
				else if (Enum.TryParse(parts[1], out ExecutionVerdict verdict) && verdict is not ExecutionVerdict.Different)
				{
					known[parts[0]] = (verdict, parts[2]);
				}
				else
				{
					known.Remove(parts[0]);
				}
			}
		}
		writer = File.AppendText(path);
		writer.WriteLine();
		writer.AutoFlush = true;
		watch = endProcess is null ? null : new Timer(method => endProcess.Invoke((string)method!), "a method hangs", Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
	}

	/// <summary>
	/// What is known about the runs of some bodies, or null.
	/// </summary>
	public (ExecutionVerdict Verdict, string Note)? Find(string key)
	{
		return known.TryGetValue(key, out (ExecutionVerdict, string) result) ? result : null;
	}

	/// <summary>
	/// Writes down that the runs of a method begin.
	/// </summary>
	public void Start(string key, string method)
	{
		writer.WriteLine($"{key}\t{Begin}\t{method}");
		watch?.Change(TimeLimit, Timeout.InfiniteTimeSpan);
	}

	/// <summary>
	/// Writes down what the runs said.
	/// </summary>
	public void Finish(string key, ExecutionVerdict verdict, string note)
	{
		watch?.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
		known[key] = (verdict, note.ReplaceLineEndings(" ").Replace('\t', ' '));
		writer.WriteLine($"{key}\t{verdict}\t{known[key].Note}");
	}

	public void Dispose()
	{
		watch?.Dispose();
		writer.Dispose();
	}
}
