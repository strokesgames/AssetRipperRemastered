using AssetRipper.Export.UnityProjects.ProjectRepair.Compilation;
using AssetRipper.Export.UnityProjects.ProjectRepair.Repairs;
using AssetRipper.Export.UnityProjects.ProjectRepair.Unity;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Comparison;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Reports;

/// <summary>
/// Says the result of a repair in a few plain sentences.
/// </summary>
internal static class RepairMessage
{
	private const int MaxNames = 20;

	/// <summary>
	/// Creates the message.
	/// </summary>
	/// <param name="result">The result without its message.</param>
	/// <param name="wasCompared">Whether the methods were compared with the ones before the repair.</param>
	public static string Create(ProjectRepairResult result, bool wasCompared)
	{
		List<string> sentences = [];
		string compiler = $"the compiler of Unity {result.EditorVersion}";
		switch (result.Outcome)
		{
			case ProjectRepairOutcome.CompilesInUnity:
				sentences.Add($"Unity {result.EditorVersion} opened a copy of the scripts and compiled all of them.");
				break;
			case ProjectRepairOutcome.RefusedByUnity:
				sentences.Add($"The scripts compile with {compiler}, but Unity does not accept the project: {string.Join(' ', result.Unity.Refusals.Take(3))}".TrimEnd(' ', ':') + (result.Unity.Refusals.Count == 0 ? "." : ""));
				break;
			case ProjectRepairOutcome.ErrorsLeft:
				int failing = result.Assemblies.Count(assembly => !assembly.Compiles);
				int compiling = result.Assemblies.Count - failing;
				sentences.Add($"{Count(result.ErrorsAfter, "error is", "errors are")} left in {Count(failing, "assembly", "assemblies")} with {compiler}.");
				if (compiling > 0)
				{
					sentences.Add($"The other {Count(compiling, "assembly compiles", "assemblies compile")}.");
				}
				break;
			default:
				sentences.Add($"The scripts compile with {compiler}.");
				sentences.Add(result.Unity.State is UnityProofState.CouldNotCheck ? $"Unity itself could not check them: {result.Unity.Message}" : "Unity itself was not asked.");
				break;
		}
		if (result.IsOtherVersion)
		{
			sentences.Add($"This is not the version of the game ({result.ProjectVersion}), so errors can appear that the right version does not have.");
		}

		sentences.Add(result.Changes.Count == 0 ? "Nothing was changed." : GetLosses(result));
		if (result.Logic.RepairedNotCompared > 0)
		{
			sentences.Add($"{Count(result.Logic.RepairedNotCompared, "repaired method", "repaired methods")} could not be compared with the code before the repair, because the assembly still has errors.");
		}
		if (!wasCompared)
		{
			sentences.Add("Nothing was compared with the code before the repair, so it is not known if any of the scripts still does the same.");
		}
		else
		{
			AddComparison(sentences, result.Logic);
			int doubtful = result.UndecidedMethods.Count(method => BodyComparer.HasSeenDifference(method.Detail));
			if (doubtful > 0)
			{
				sentences.Add($"Attention: in {Count(doubtful, "method", "methods")} the comparison saw a difference, but could not follow the code behind a call, so {(doubtful == 1 ? "it is" : "they are")} not shown to do the same as in the game. The report lists {(doubtful == 1 ? "it" : "them")}.");
			}
		}
		return string.Join(' ', sentences);
	}

	/// <summary>
	/// Says what the comparison of the methods knows, and no more than that.
	/// </summary>
	private static void AddComparison(List<string> sentences, RepairLogic logic)
	{
		if (logic.RepairedOnlyCompiled > 0)
		{
			sentences.Add($"{Count(logic.RepairedOnlyCompiled, "repaired method compiles, but it is", "repaired methods compile, but it is")} not shown that the code still does the same.");
		}
		if (logic.RepairedSame > 0 && logic.RepairedSameWhereCompared > 0)
		{
			sentences.Add($"Of the other repaired methods, {logic.RepairedSame} {(logic.RepairedSame == 1 ? "is" : "are")} proven to do the same as before, and {logic.RepairedSameWhereCompared} {(logic.RepairedSameWhereCompared == 1 ? "does" : "do")} the same everywhere they were compared.");
		}
		else if (logic.RepairedSame > 0)
		{
			sentences.Add("The other repaired methods are proven to do the same as before.");
		}
		else if (logic.RepairedSameWhereCompared > 0)
		{
			sentences.Add("The other repaired methods do the same as before everywhere they were compared, which is not everywhere.");
		}
		int different = logic.UntouchedDifferent + logic.RepairedDifferent;
		if (different > 0)
		{
			sentences.Add($"Attention: {Count(different, "method does", "methods do")} something else than in the game, or the comparison did not understand {(different == 1 ? "it. The repair did not change this method" : "them. The repair did not change these methods")}, and the report says what is different.");
		}
	}

	/// <summary>
	/// Lists names in one sentence, but not too many.
	/// </summary>
	public static string List(IReadOnlyCollection<string> names)
	{
		string list = string.Join(", ", names.Take(MaxNames));
		return names.Count > MaxNames ? $"{list} and {names.Count - MaxNames} more" : list;
	}

	/// <summary>
	/// A number with the right word.
	/// </summary>
	public static string Count(int number, string one, string many) => $"{number} {(number == 1 ? one : many)}";

	/// <summary>
	/// Says what became of the errors, and everything that is gone.
	/// </summary>
	private static string GetLosses(ProjectRepairResult result)
	{
		RepairLogic logic = result.Logic;
		int clarified = result.Changes.Count(change => change.Code == CompilerMessage.NoError);
		// New errors can come up when others are gone, so the difference of the two numbers says nothing.
		List<string> parts = result.ErrorsAfter > 0 ? [$"There were {Count(result.ErrorsBefore, "error", "errors")} before the repair"]
			: result.ErrorsBefore > 0 || clarified == 0 ? [$"{Count(result.ErrorsBefore, "error was", "errors were")} repaired"]
			: [];
		if (clarified > 0)
		{
			parts.Add($"{Count(clarified, "place was", "places were")} written in another way, because the compiler understood something else than the game does");
		}
		int count = parts.Count;
		if (logic.Emptied > 0)
		{
			parts.Add($"{Count(logic.Emptied, "method", "methods")} had to be emptied");
		}
		if (logic.Removed > 0)
		{
			parts.Add($"{Count(logic.Removed, "member", "members")} had to be removed");
		}
		int values = result.Changes.Count(change => change.Effect is RepairEffect.RemovesPart && change.Methods.Count > 0);
		if (values > 0)
		{
			parts.Add($"{Count(values, "field does", "fields do")} not get {(values == 1 ? "its" : "their")} first value any more");
		}
		int attributes = result.Changes.Count(change => change.Effect is RepairEffect.RemovesPart && change.Methods.Count == 0);
		if (attributes > 0)
		{
			parts.Add($"{Count(attributes, "attribute", "attributes")} had to be taken out");
		}
		if (parts.Count == count)
		{
			parts.Add("no code was lost");
		}
		return $"{string.Join(", ", parts)}.";
	}
}
