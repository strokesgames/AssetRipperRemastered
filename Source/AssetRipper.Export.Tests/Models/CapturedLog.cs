using AssetRipper.Import.Logging;

namespace AssetRipper.Export.Tests.Models;

/// <summary>
/// Collects what is logged while something runs.
/// </summary>
/// <remarks>
/// The logger is static and does not expect a new listener while it is in use, so a test with this has to run alone, with
/// NotInParallel and no key.
/// </remarks>
internal sealed class CapturedLog : ILogger
{
	private readonly Lock gate = new();
	private readonly List<string> lines = [];

	private CapturedLog()
	{
	}

	/// <returns>One line for each message, in the form "Info: message".</returns>
	public static List<string> Run(Action action)
	{
		CapturedLog log = new();
		Logger.Add(log);
		try
		{
			action();
		}
		finally
		{
			Logger.Remove(log);
		}
		return log.lines;
	}

	public void Log(LogType type, LogCategory category, string message)
	{
		lock (gate)
		{
			lines.Add($"{type}: {message}");
		}
	}

	public void BlankLine(int numLines)
	{
	}
}
