using AssetRipper.Export.UnityProjects.ProjectRepair.Compilation;
using AssetRipper.Export.UnityProjects.ProjectRepair.Saving;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Comparison;
using AssetRipper.Import.Logging;
using System.Text;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Reports;

/// <summary>
/// Writes the result of a repair for programs and for people.
/// </summary>
internal static class RepairReportWriter
{
	/// <summary>
	/// The name of the report for programs, <see cref="ProjectRepairResult.ToJson"/>.
	/// </summary>
	public const string JsonFileName = "RepairReport.json";

	/// <summary>
	/// The name of the report for people.
	/// </summary>
	public const string TextFileName = "RepairReport.md";

	/// <summary>
	/// Writes both reports. The repair is done already, so a failure is only logged.
	/// </summary>
	/// <param name="result">The result.</param>
	/// <param name="repairFolder">The folder <c>AuxiliaryFiles/ProjectRepair</c>.</param>
	public static void Write(ProjectRepairResult result, string repairFolder)
	{
		try
		{
			Directory.CreateDirectory(repairFolder);
			File.WriteAllText(Path.Join(repairFolder, JsonFileName), result.ToJson());
			File.WriteAllText(Path.Join(repairFolder, TextFileName), CreateText(result));
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			Logger.Error(LogCategory.Export, "The report of the repair could not be written.", exception);
		}
	}

	/// <summary>
	/// The report for people.
	/// </summary>
	public static string CreateText(ProjectRepairResult result)
	{
		StringBuilder text = new();
		text.Append("# Repair of the exported project\n\n").Append(Escape(result.Message)).Append("\n\n");
		text.Append($"- Version of the project: {result.ProjectVersion}\n- Editor: Unity {result.EditorVersion}\n- Errors: {result.ErrorsBefore} before, {result.ErrorsAfter} after\n- Rounds: {result.Rounds}, in {result.Seconds} seconds\n");

		RepairLogic logic = result.Logic;
		text.Append("\n## Does the code still do the same?\n\nEvery compiled method was compared with the one from before the repair.\n\n");
		text.Append("| Methods | Not touched | Repaired |\n|---|---|---|\n");
		text.Append($"| Proven to do the same | {logic.UntouchedSame} | {logic.RepairedSame} |\n");
		text.Append($"| The same everywhere they were compared | {logic.UntouchedSameWhereCompared} | {logic.RepairedSameWhereCompared} |\n");
		text.Append($"| The comparison could not decide | {logic.UntouchedNotComparable} | {logic.RepairedOnlyCompiled} |\n");
		text.Append($"| Look different from the ones in the game | {logic.UntouchedDifferent} | {logic.RepairedDifferent} |\n");
		text.Append($"| Not compared, because their assembly still has errors | | {logic.RepairedNotCompared} |\n");
		text.Append($"\n- Emptied by the repair: {logic.Emptied}\n- Removed by the repair: {logic.Removed}\n- Constructors that do not give a field its first value any more: {logic.WithoutFirstValue}\n- Added, because C# wants them: {logic.Added}\n- Empty before the repair already: {logic.EmptyBefore}\n");

		AppendChanges(text, "What is gone", result.Changes.Where(change => change.WhyNotLess is not null));
		AppendChanges(text, "What was written in another way", result.Changes.Where(change => change.WhyNotLess is null));

		if (result.DifferentMethods.Count > 0)
		{
			text.Append("\n## Methods that look different\n\nThe repair did not change these methods. The export wrote them like that, the libraries of this editor are not the same as those of the game, or the comparison did not understand them. Look at them before you trust them.\n\n");
			foreach (ComparedMethod method in result.DifferentMethods)
			{
				text.Append($"- {Code(method.Method)} in {Code(method.Assembly)}: {Escape(method.Detail ?? "it is missing")}\n");
			}
		}
		List<ComparedMethod> doubtful = [.. result.UndecidedMethods.Where(method => BodyComparer.HasSeenDifference(method.Detail))];
		if (doubtful.Count > 0)
		{
			text.Append("\n## Methods with a difference that nobody could follow\n\nThe comparison saw a difference in these methods, but the code behind a call in them cannot be followed, so it is not known if they do the same as in the game. Writing them more exactly did not settle it. Look at them before you trust them.\n\n");
			foreach (ComparedMethod method in doubtful)
			{
				text.Append($"- {Code(method.Method)} in {Code(method.Assembly)}: {Escape(method.Detail!)}\n");
			}
		}
		if (result.UndecidedMethods.Count > 0)
		{
			text.Append($"\n{RepairMessage.Count(result.UndecidedMethods.Count, "method that the comparison could not decide is", "methods that the comparison could not decide are")} in the list `undecided_methods` of `{JsonFileName}`.\n");
		}
		if (result.Errors.Count > 0)
		{
			text.Append("\n## Errors that are left\n\n");
			foreach (RepairError error in result.Errors)
			{
				text.Append($"- {Code(error.File is null ? error.Assembly : $"{error.File}({error.Line},{error.Column})")}: {error.Code}: {Escape(error.Text)}\n");
			}
		}
		if (result.Unity.Refusals.Count > 0 || result.Unity.Message is not null)
		{
			text.Append("\n## Unity\n\n");
			foreach (string line in (string[])[.. result.Unity.Message is null ? [] : (string[])[result.Unity.Message], .. result.Unity.Refusals])
			{
				text.Append($"- {Escape(line)}\n");
			}
		}
		if (result.Notes.Count > 0)
		{
			text.Append("\n## Notes\n\n");
			foreach (string note in result.Notes)
			{
				text.Append($"- {Escape(note)}\n");
			}
		}
		if (result.Changes.Count > 0)
		{
			text.Append($"\n## How to undo it\n\nCopy everything in the folder `{RepairJournal.BeforeFolder}` beside this file over the folder `ExportedProject`. Files named `csc.rsp` that are not in `{RepairJournal.BeforeFolder}` were added and can be deleted.\n");
		}
		return text.ToString();
	}

	private static void AppendChanges(StringBuilder text, string title, IEnumerable<RepairedPlace> changes)
	{
		bool isFirst = true;
		foreach (IGrouping<string, RepairedPlace> file in changes.GroupBy(change => change.File, StringComparer.Ordinal))
		{
			if (isFirst)
			{
				text.Append($"\n## {title}\n");
				isFirst = false;
			}
			text.Append($"\n{Code(file.Key)}\n\n");
			foreach (RepairedPlace change in file)
			{
				text.Append($"- {(change.Member is null ? "" : $"{Code(change.Member)}: ")}{Escape(change.Description)} {(change.Code == CompilerMessage.NoError ? "" : $"The compiler said {change.Code}: ")}{Escape(change.CompilerMessage.TrimEnd('.'))}.");
				if (change.WhyNotLess is not null)
				{
					text.Append($" Why nothing less: {Escape(change.WhyNotLess)}");
				}
				if (change.Logic is { } result)
				{
					text.Append($" ({GetText(result)})");
				}
				text.Append('\n');
			}
		}
	}

	private static string GetText(Logic.LogicResult result)
	{
		return result switch
		{
			Logic.LogicResult.Same => "proven to do the same",
			Logic.LogicResult.SameWhereCompared => "the same everywhere it was compared",
			Logic.LogicResult.EmptyBefore => "it was empty before the repair already",
			Logic.LogicResult.NotComparable => "it compiles, but nobody could show that it does the same",
			_ => result.ToString(),
		};
	}

	/// <summary>
	/// Names come from the game and can have any characters.
	/// </summary>
	private static string Code(string text) => $"`{OneLine(text).Replace('`', '\'')}`";

	private static string Escape(string text)
	{
		return OneLine(text).Replace("\\", "\\\\").Replace("<", "\\<").Replace("*", "\\*").Replace("_", "\\_").Replace("`", "\\`").Replace("[", "\\[");
	}

	private static string OneLine(string text) => string.Join(' ', text.Split(['\r', '\n', '\u0085', '\u2028', '\u2029'], StringSplitOptions.RemoveEmptyEntries));
}
