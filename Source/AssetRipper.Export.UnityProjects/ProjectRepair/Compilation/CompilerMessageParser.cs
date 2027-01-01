using System.Text.RegularExpressions;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Compilation;

/// <summary>
/// Reads the errors in the output of the C# compiler. The log of Unity has them in the same form.
/// </summary>
internal static partial class CompilerMessageParser
{
	/// <summary>
	/// Finds the errors, each once. Warnings and all other lines are left out.
	/// </summary>
	/// <param name="output">The output or the log.</param>
	/// <param name="getRelativePath">Turns the path in a message into one relative to the project, or into null if the file does not belong to it.</param>
	public static IReadOnlyList<CompilerMessage> Parse(string output, Func<string, string?> getRelativePath)
	{
		List<CompilerMessage> result = [];
		HashSet<CompilerMessage> seen = [];
		foreach (ReadOnlySpan<char> line in output.AsSpan().EnumerateLines())
		{
			if (ParseLine(line.Trim().ToString(), getRelativePath) is { } message && seen.Add(message))
			{
				result.Add(message);
			}
		}
		return result;
	}

	private static CompilerMessage? ParseLine(string line, Func<string, string?> getRelativePath)
	{
		if (!line.Contains("error ", StringComparison.Ordinal))
		{
			return null;
		}
		Match match = PlacePattern.Match(line);
		if (match.Success && getRelativePath.Invoke(match.Groups["file"].Value) is { } file)
		{
			return new CompilerMessage(file, int.Parse(match.Groups["line"].ValueSpan), int.Parse(match.Groups["column"].ValueSpan), match.Groups["code"].Value, match.Groups["text"].Value);
		}
		match = match.Success ? match : GeneralPattern.Match(line);
		return match.Success ? new CompilerMessage(null, 0, 0, match.Groups["code"].Value, match.Groups["text"].Value) : null;
	}

	/// <summary>
	/// The name of a file can have brackets with numbers too, but no error behind them.
	/// </summary>
	[GeneratedRegex(@"^(?<file>.+?)\((?<line>\d{1,9}),(?<column>\d{1,9})(?:,\d+,\d+)?\): error (?<code>[A-Z]+\d+): (?<text>.*)$")]
	private static partial Regex PlacePattern { get; }

	/// <summary>
	/// An error without a place, such as a library that cannot be read.
	/// </summary>
	[GeneratedRegex(@"^(?:[^:]+ : )?error (?<code>[A-Z]+\d+): (?<text>.*)$")]
	private static partial Regex GeneralPattern { get; }
}
