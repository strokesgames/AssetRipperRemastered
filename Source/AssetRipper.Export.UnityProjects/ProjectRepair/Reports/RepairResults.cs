using AssetRipper.Export.UnityProjects.ProjectRepair.Logic;
using AssetRipper.Export.UnityProjects.ProjectRepair.Loop;
using AssetRipper.Export.UnityProjects.ProjectRepair.Repairs;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Reports;

/// <summary>
/// Sums up what the loop did.
/// </summary>
/// <param name="loop">The loop after its end.</param>
/// <param name="review">The comparison of the methods.</param>
/// <param name="stubs">The methods that had no code before the repair, and the names of all methods.</param>
/// <param name="paths">Takes the folders of this computer out of the messages.</param>
internal sealed class RepairResults(RepairLoop loop, LogicReview review, StubTokens stubs, PathCleaner paths)
{
	/// <summary>
	/// The result of every assembly with source.
	/// </summary>
	public IReadOnlyList<RepairedAssembly> GetAssemblies()
	{
		CompiledAssemblies assemblies = loop.Assemblies;
		return [.. assemblies.Names.Select(name => new RepairedAssembly(
			name,
			assemblies.GetLibrary(name) is not null,
			assemblies.GetFirstErrorCount(name),
			assemblies.GetErrors(name).Count,
			loop.Changes.Where(change => change.Assembly == name).Select(change => change.Target).Distinct(StringComparer.Ordinal).Count()))];
	}

	/// <summary>
	/// The errors that are left.
	/// </summary>
	public IReadOnlyList<RepairError> GetErrors()
	{
		return [.. loop.Assemblies.Names.SelectMany(name => loop.Assemblies.GetErrors(name)
			.Select(error => new RepairError(name, error.File, error.Line, error.Column, error.Code, paths.Clean(error.Text))))];
	}

	/// <summary>
	/// Every change, the ones that take something away first.
	/// </summary>
	public IReadOnlyList<RepairedPlace> GetChanges()
	{
		return [.. loop.Changes
			.OrderByDescending(change => change.TakesAway)
			.ThenBy(change => change.Assembly, StringComparer.Ordinal)
			.ThenBy(change => change.Target, StringComparer.Ordinal)
			.Select(change => new RepairedPlace(
				change.Assembly,
				change.Target,
				change.Target == change.Place.File ? change.Member : null,
				// Without an attribute a method still has its code, so it is not one of the methods that lost something.
				[.. (change.TakesAway ? change.LostMethods : change.Methods).Order().Select(method => stubs.GetName(change.Assembly, method))],
				change.Repair,
				change.Effect,
				change.Message.Code,
				paths.Clean(change.Message.Text),
				paths.Clean(change.Description),
				change.WhyNotLess,
				GetLogic(change)))];
	}

	/// <summary>
	/// Counts the methods. Each one is counted once.
	/// </summary>
	public RepairLogic CountMethods()
	{
		int untouchedSame = 0, untouchedSameWhereCompared = 0, untouchedNotComparable = 0, untouchedDifferent = 0;
		int repairedSame = 0, repairedSameWhereCompared = 0, repairedOnlyCompiled = 0, repairedNotCompared = 0;
		int emptied = 0, removed = 0, emptyBefore = 0, repairedDifferent = 0, withoutFirstValue = 0;
		foreach (string assembly in loop.Assemblies.Names)
		{
			IReadOnlySet<int> empty = stubs.Get(assembly);
			IReadOnlySet<int> repaired = review.GetRepaired(assembly);
			IReadOnlySet<int> replaced = review.GetReplaced(assembly);
			if (loop.Assemblies.GetLibrary(assembly) is null)
			{
				repairedNotCompared += GetChangedMethods(assembly).Count(method => !empty.Contains(method));
				continue;
			}
			if (review.HasFailed)
			{
				repairedOnlyCompiled += GetChangedMethods(assembly).Count(method => !empty.Contains(method));
			}
			foreach (MethodLogic method in review.GetResults(assembly).Where(method => method.Result is not LogicResult.MadeByCompiler && !replaced.Contains(method.Key.Token)))
			{
				bool isRepaired = repaired.Contains(method.Key.Token);
				switch (method.Result)
				{
					case LogicResult.EmptyBefore:
						emptyBefore++;
						break;
					case LogicResult.Same when isRepaired:
						repairedSame++;
						break;
					case LogicResult.Same:
						untouchedSame++;
						break;
					case LogicResult.SameWhereCompared when isRepaired:
						repairedSameWhereCompared++;
						break;
					case LogicResult.SameWhereCompared:
						untouchedSameWhereCompared++;
						break;
					case LogicResult.NotComparable when isRepaired:
						repairedOnlyCompiled++;
						break;
					case LogicResult.NotComparable:
						untouchedNotComparable++;
						break;
					case LogicResult.Different or LogicResult.Missing when isRepaired:
						repairedDifferent++;
						break;
					default:
						untouchedDifferent++;
						break;
				}
			}

			HashSet<int> counted = [];
			foreach (ScriptChange change in loop.Changes.Where(change => change.Assembly == assembly && change.TakesAway).OrderByDescending(change => change.Level))
			{
				if (change.LostMethods.Count == 0 && change.Effect is RepairEffect.RemovesMember)
				{
					// A field has no method, but it is gone too.
					removed++;
				}
				foreach (int method in change.LostMethods.Where(counted.Add))
				{
					if (empty.Contains(method))
					{
						emptyBefore++;
					}
					else if (change.Effect is RepairEffect.EmptiesBody)
					{
						emptied++;
					}
					else if (change.Effect is RepairEffect.RemovesMember)
					{
						removed++;
					}
					else
					{
						withoutFirstValue++;
					}
				}
			}
		}
		int added = loop.Changes.Count(change => change.Effect is RepairEffect.AddsMember);
		return new RepairLogic(untouchedSame, untouchedSameWhereCompared, untouchedNotComparable, untouchedDifferent, repairedSame, repairedSameWhereCompared, repairedOnlyCompiled, repairedNotCompared, emptied, removed, added, emptyBefore, repairedDifferent, withoutFirstValue);
	}

	/// <summary>
	/// The methods that look different, although no repair changed them. The export wrote them like that, or the comparison did not understand them.
	/// </summary>
	public IReadOnlyList<ComparedMethod> GetDifferent()
	{
		return GetMethods((method, isRepaired) => method.Result is LogicResult.Different or LogicResult.Missing);
	}

	/// <summary>
	/// The methods that the comparison could not decide.
	/// </summary>
	public IReadOnlyList<ComparedMethod> GetUndecided()
	{
		return GetMethods((method, isRepaired) => method.Result is LogicResult.NotComparable);
	}

	/// <summary>
	/// The names of the repaired methods that nobody could compare.
	/// </summary>
	public IReadOnlyList<string> GetOnlyCompiled()
	{
		return [.. GetMethods((method, isRepaired) => isRepaired && method.Result is LogicResult.NotComparable).Select(method => method.Method)];
	}

	private List<ComparedMethod> GetMethods(Func<MethodLogic, bool, bool> condition)
	{
		List<ComparedMethod> methods = [];
		foreach (string assembly in loop.Assemblies.Names)
		{
			IReadOnlySet<int> repaired = review.GetRepaired(assembly);
			IReadOnlySet<int> replaced = review.GetReplaced(assembly);
			methods.AddRange(review.GetResults(assembly)
				.Where(method => !replaced.Contains(method.Key.Token) && condition.Invoke(method, repaired.Contains(method.Key.Token)))
				.Select(method => new ComparedMethod(assembly, method.Method, method.Detail is null ? null : paths.Clean(method.Detail)))
				.OrderBy(method => method.Method, StringComparer.Ordinal));
		}
		return methods;
	}

	/// <summary>
	/// The methods whose source a repair changed without taking them away.
	/// </summary>
	private HashSet<int> GetChangedMethods(string assembly)
	{
		return [.. loop.Changes.Where(change => change.Assembly == assembly && !change.TakesAway).SelectMany(change => change.Methods)];
	}

	private LogicResult? GetLogic(ScriptChange change)
	{
		if (change.Methods.Count == 0)
		{
			return null;
		}
		if (change.TakesAway)
		{
			return change.LostMethods.Count > 0 && change.LostMethods.All(stubs.Get(change.Assembly).Contains) ? LogicResult.EmptyBefore : null;
		}
		IEnumerable<LogicResult> results = review.GetResults(change.Assembly)
			.Where(method => change.Methods.Contains(method.Key.Token))
			.Select(method => method.Result);
		// A method that was empty before says nothing about a repair that takes nothing away, for example at a field or for the whole file.
		return results.Where(result => result is not LogicResult.EmptyBefore).OrderByDescending(GetSeverity).Select(result => (LogicResult?)result).FirstOrDefault();
	}

	private static int GetSeverity(LogicResult result)
	{
		return result switch
		{
			LogicResult.Different => 6,
			LogicResult.Missing => 5,
			LogicResult.NotComparable => 4,
			LogicResult.SameWhereCompared => 3,
			LogicResult.Same => 2,
			LogicResult.EmptyBefore => 1,
			_ => 0,
		};
	}
}
