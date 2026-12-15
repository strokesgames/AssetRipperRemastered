using AssetRipper.Import.Logging;

namespace AssetRipper.Import.Tests.Il2CppMetadata;

/// <summary>
/// Keeps every message logged while it is registered with <see cref="Logger"/>.
/// </summary>
internal sealed class CapturingLogger : ILogger
{
	private readonly Lock gate = new();
	private readonly List<(LogType Type, string Message)> messages = [];

	/// <summary>
	/// A copy of the messages logged so far.
	/// </summary>
	public List<(LogType Type, string Message)> Messages
	{
		get
		{
			lock (gate)
			{
				return [.. messages];
			}
		}
	}

	/// <inheritdoc/>
	public void Log(LogType type, LogCategory category, string message)
	{
		lock (gate)
		{
			messages.Add((type, message));
		}
	}

	/// <inheritdoc/>
	public void BlankLine(int numLines)
	{
	}
}
