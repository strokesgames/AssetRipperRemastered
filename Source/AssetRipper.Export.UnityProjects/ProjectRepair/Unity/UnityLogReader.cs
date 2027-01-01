using AssetRipper.Export.UnityProjects.ProjectRepair.Compilation;
using System.Text.RegularExpressions;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Unity;

/// <summary>
/// Finds out from the log of a Unity editor what became of the scripts of a project.
/// </summary>
/// <remarks>
/// The exit code of Unity does not tell it, and a log without errors does not either: a library that one of Unity's own tools cannot read ends
/// the whole compilation without an error in a script.
/// </remarks>
/// <param name="projectPath">The folder of the project that Unity opened.</param>
internal sealed partial class UnityLogReader(string projectPath)
{
	private const int MaxTextLength = 300;
	private const string CompilationTime = "AssetDatabase: script compilation time:";
	private const string BuildSucceeded = "*** Tundra build success";
	private const string CompilerErrors = "Scripts have compiler errors";
	private const string FailedStep = "## Script Compilation Error for: ";
	private const string FailedStepOutput = "## Output:";

	/// <summary>
	/// Lines that explain why Unity stops, the first one that fits counts. If a line ends with a colon, the reason is in the next one.
	/// </summary>
	private static readonly string[] KnownProblems =
	[
		"BatchMode: Unity has not been activated with a valid License",
		"No valid Unity Editor license found",
		"It looks like another Unity instance is running with this project open",
		"An error occurred while resolving packages:",
		"Aborting batchmode due to",
		"Fatal Error!",
	];

	/// <summary>
	/// Lines that say nothing about the reason, although they often are the last ones.
	/// </summary>
	private static readonly string[] UselessLines = ["[Licensing", "at ", "UnityEngine.", "UnityEditor.", "Exiting ", "(Filename:", "##", "***", "Cleanup mono", "debugger-agent:"];

	private readonly Dictionary<(string? File, int Line, int Column, string Code), CompilerMessage> errors = [];
	private readonly List<string> refusals = [];
	private readonly List<string> stepOutput = [];
	private string? failedStep;
	private bool isStepOutput;
	private int problemRank = int.MaxValue;
	private bool isProblemNext;

	/// <summary>
	/// Whether Unity is done with the scripts, with or without success. If it compiles them again later, this stays true.
	/// </summary>
	public bool HasCompiled { get; private set; }

	/// <summary>
	/// Whether Unity did not accept the scripts or a library.
	/// </summary>
	public bool HasFailed { get; private set; }

	/// <summary>
	/// The errors in the scripts of the project.
	/// </summary>
	public IReadOnlyList<CompilerMessage> Errors => [.. errors.Values];

	/// <summary>
	/// What else Unity did not accept, one sentence each.
	/// </summary>
	public IReadOnlyList<string> Refusals => refusals;

	/// <summary>
	/// Why Unity ended without compiling the scripts, or null if it did not say so.
	/// </summary>
	public string? Problem { get; private set; }

	/// <summary>
	/// The last line that can explain something, or null.
	/// </summary>
	public string? LastLine { get; private set; }

	/// <summary>
	/// Reads the next line.
	/// </summary>
	public void Read(string line)
	{
		string text = line.Trim();
		if (text.StartsWith(FailedStep, StringComparison.Ordinal))
		{
			FinishStep();
			failedStep = text[FailedStep.Length..];
		}
		else if (text.StartsWith(FailedStepOutput, StringComparison.Ordinal))
		{
			isStepOutput = failedStep is not null;
		}
		else if (text.StartsWith(BuildSucceeded, StringComparison.Ordinal))
		{
			// Whatever went wrong before was repaired by Unity itself, for example by its updater for old scripts.
			FinishStep();
			errors.Clear();
			refusals.Clear();
			HasFailed = false;
		}
		else if (text.StartsWith(CompilationTime, StringComparison.Ordinal))
		{
			FinishStep();
			HasCompiled = true;
			HasFailed = errors.Count > 0 || refusals.Count > 0;
		}
		else if (text.StartsWith(CompilerErrors, StringComparison.Ordinal))
		{
			FinishStep();
			HasCompiled = true;
			HasFailed = true;
			if (errors.Count == 0 && refusals.Count == 0)
			{
				refusals.Add(LastLine ?? CompilerErrors);
			}
		}
		else if (!TryReadError(text))
		{
			if (isStepOutput && text.Length > 0)
			{
				stepOutput.Add(text);
			}
			ReadProblem(text);
			if (text.Length > 0 && !UselessLines.Any(start => text.StartsWith(start, StringComparison.Ordinal)))
			{
				LastLine = Clean(text);
			}
		}
	}

	/// <summary>
	/// Reads what is left when the log has ended.
	/// </summary>
	public void Finish()
	{
		FinishStep();
	}

	private bool TryReadError(string text)
	{
		Match match = ErrorPattern.Match(text);
		if (!match.Success)
		{
			return false;
		}
		string code = match.Groups["code"].Value;
		string message = Clean(ProjectFilePattern.Replace(match.Groups["text"].Value, ""));
		string? file = match.Groups["file"].Success ? GetRelativePath(match.Groups["file"].Value) : null;
		if (file is not null && file.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase))
		{
			int line = Parse(match.Groups["line"].Value);
			int column = Parse(match.Groups["column"].Value);
			// Unity writes most errors twice or more, and once it adds an advice.
			errors.TryAdd((file, line, column, code), new CompilerMessage(file, line, column, code, message));
		}
		else
		{
			AddRefusal(file is null ? $"{code}: {message}" : $"{file}: {code}: {message}");
		}
		return true;
	}

	/// <summary>
	/// One step of the compilation failed. For the compiler, the errors say why, and for all other programs their output does.
	/// </summary>
	private void FinishStep()
	{
		if (failedStep is { } step && FailedStepPattern.Match(step) is { Success: true } match && (stepOutput.Count > 0 || errors.Count == 0 && refusals.Count == 0))
		{
			string reason = stepOutput.FirstOrDefault(line => line.Contains("exception", StringComparison.OrdinalIgnoreCase) || line.Contains("error", StringComparison.OrdinalIgnoreCase))
				?? stepOutput.FirstOrDefault()
				?? "it did not say why";
			string tool = match.Groups["tool"].Value;
			if (tool is not "Csc" || errors.Count == 0 && refusals.Count == 0)
			{
				AddRefusal($"{GetLibraryName(match.Groups["file"].Value)} cannot be used, {tool} failed: {Clean(reason)}");
			}
		}
		failedStep = null;
		isStepOutput = false;
		stepOutput.Clear();
	}

	private void AddRefusal(string refusal)
	{
		if (!refusals.Contains(refusal, StringComparer.Ordinal))
		{
			refusals.Add(refusal);
		}
	}

	private void ReadProblem(string text)
	{
		if (text.Length == 0)
		{
			return;
		}
		int rank = Array.FindIndex(KnownProblems, start => text.StartsWith(start, StringComparison.OrdinalIgnoreCase));
		if (rank >= 0 && rank < problemRank)
		{
			problemRank = rank;
			Problem = Clean(text);
			isProblemNext = text.EndsWith(':');
		}
		else if (isProblemNext)
		{
			// The list of packages has a headline of its own.
			Problem = $"{Problem} {Clean(text)}";
			isProblemNext = text.EndsWith(':');
		}
	}

	/// <summary>
	/// Unity writes paths of the project relative to it, but MSBuild in Unity 7 does not.
	/// </summary>
	private string GetRelativePath(string path)
	{
		return Clean(path).Replace('\\', '/');
	}

	/// <summary>
	/// Takes the folder of the copy out, which is not the one of the project and is deleted in the end.
	/// </summary>
	private string Clean(string text)
	{
		foreach (string folder in (string[])[projectPath, projectPath.Replace('\\', '/')])
		{
			text = text.Replace($"{folder}\\", "", StringComparison.OrdinalIgnoreCase).Replace($"{folder}/", "", StringComparison.OrdinalIgnoreCase);
		}
		return text.Length > MaxTextLength ? text[..MaxTextLength] : text;
	}

	/// <summary>
	/// A result of a tool has the name of the library with a number behind it, such as <c>Library/Bee/artifacts/mvdfrm/Game.dll_C2ECBB3A0DF77958.mvfrm</c>.
	/// </summary>
	private static string GetLibraryName(string path)
	{
		string name = path[(path.LastIndexOfAny(['/', '\\']) + 1)..];
		int end = name.IndexOf(".dll", StringComparison.OrdinalIgnoreCase);
		return end < 0 ? name : name[..(end + ".dll".Length)];
	}

	private static int Parse(string number)
	{
		return int.TryParse(number, out int value) ? value : 0;
	}

	[GeneratedRegex(@"^(?:(?<file>\S.*?)\((?<line>\d+),(?<column>\d+)\): )?error (?<code>[A-Z]+\d+): (?<text>.*)$")]
	private static partial Regex ErrorPattern { get; }

	/// <summary>
	/// What MSBuild writes behind an error.
	/// </summary>
	[GeneratedRegex(@" \[[^\]]*proj\]$")]
	private static partial Regex ProjectFilePattern { get; }

	[GeneratedRegex(@"^(?<tool>\S+) (?<file>.*?)(?: \(\+\d+ others?\))?$")]
	private static partial Regex FailedStepPattern { get; }
}
