using AssetRipper.Export.UnityProjects.ProjectRepair.Compilation;
using AssetRipper.Export.UnityProjects.ProjectRepair.Logic;
using AssetRipper.Export.UnityProjects.ProjectRepair.Repairs;
using AssetRipper.Export.UnityProjects.ProjectRepair.Sources;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Comparison;
using AssetRipper.Import.Logging;
using AssetRipper.Import.Skipping;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Loop;

/// <summary>
/// Makes sure that no repair changes what the code of the game does.
/// </summary>
/// <remarks>
/// <para>
/// The compiled methods are compared with the ones from before the repair. A repair at a method that does something else is taken back, and
/// the loop has to find another one. The end of that is a method whose code is only left as a comment: never one that does something else
/// without a word.
/// </para>
/// <para>
/// Taking something back is an experiment. If an assembly that compiled does not compile any more afterwards, or if more code is lost without
/// that repair than the methods that it changed, everything goes back to how it was, and only these methods are emptied. A repair that is
/// only a suspect, because it changed an alias or a declaration somewhere else, comes back if the method is still different without it.
/// </para>
/// <para>
/// A method can also be different although nothing was repaired, for example because the libraries of the editor have more than those of the
/// game. Then it is written more exactly, see <see cref="RepairLoop.Clarify"/>. What is still different after that is named in the report.
/// The same is tried first if an added declaration could be the reason, because the project may not compile without that one.
/// </para>
/// <para>
/// The comparison can also see a difference and still decide nothing, because it cannot follow the code behind a call. Such a method is
/// written more exactly too. If that does not settle it, the method goes back to how it was, and the message and the report name it.
/// </para>
/// </remarks>
/// <param name="check">Compares the methods, or null if nothing can compare them.</param>
/// <param name="loop">Repairs the scripts.</param>
/// <param name="compiler">Knows the project.</param>
/// <param name="sources">Opens the scripts.</param>
/// <param name="stubs">The methods that had no code before the repair.</param>
/// <param name="libraries">The assemblies of the game.</param>
internal sealed class LogicReview(ILogicCheck? check, RepairLoop loop, IScriptCompiler compiler, ScriptSources sources, StubTokens stubs, GameLibraries libraries)
{
	/// <summary>
	/// How often repairs at one method are taken back before only an empty body is left.
	/// </summary>
	private const int MaxExperiments = 5;

	/// <summary>
	/// How many suspects are looked at. Each one costs two compilations.
	/// </summary>
	private const int MaxSuspects = 10;

	private static readonly string[] AccessorPrefixes = ["get_", "set_", "add_", "remove_"];

	private readonly MethodSources methods = new(compiler, sources, libraries);
	private readonly Dictionary<string, Answer> answers = new(StringComparer.Ordinal);
	private readonly Dictionary<(MethodKey Method, string Name), int> takenBack = [];
	private readonly HashSet<(MethodKey Method, string Repair, string Target, string Description)> innocent = [];
	private readonly List<(MethodKey Method, ScriptChange Cause)> emptied = [];
	private readonly HashSet<MethodKey> unclear = [];
	private readonly HashSet<MethodKey> troubled = [];
	private Experiment? experiment;
	private int experiments;

	/// <summary>
	/// Whether the comparison failed as a whole. Then nothing is known about any method.
	/// </summary>
	public bool HasFailed { get; private set; } = check is null;

	/// <summary>
	/// The answers for an assembly that compiles.
	/// </summary>
	public IReadOnlyList<MethodLogic> GetResults(string assembly)
	{
		return !HasFailed && answers.TryGetValue(assembly, out Answer? answer) && answer.Build == loop.Assemblies.GetBuild(assembly) && loop.Assemblies.GetLibrary(assembly) is not null ? answer.Methods : [];
	}

	/// <summary>
	/// The methods that repairs changed on purpose, together with what the compiler made for them. They are not compared.
	/// </summary>
	public IReadOnlySet<int> GetReplaced(string assembly)
	{
		return methods.AddGenerated(assembly, loop.Changes.Where(change => change.Assembly == assembly).SelectMany(change => change.LostMethods));
	}

	/// <summary>
	/// The methods whose source a repair changed or that had an error, together with what the compiler made for them.
	/// </summary>
	public IReadOnlySet<int> GetRepaired(string assembly)
	{
		IEnumerable<int> broken = loop.BrokenMethods.Where(method => method.Assembly == assembly).Select(method => method.Method);
		IEnumerable<int> changed = loop.Changes.Where(change => change.Assembly == assembly && !change.TakesAway).SelectMany(change => change.Methods);
		HashSet<int> repaired = [.. methods.AddGenerated(assembly, broken.Concat(changed))];
		repaired.ExceptWith(GetReplaced(assembly));
		return repaired;
	}

	/// <summary>
	/// Looks at the compiled scripts after the loop has come to an end.
	/// </summary>
	/// <param name="control">Pauses and cancels the work and gets its progress, or null.</param>
	/// <returns>True if something was taken back, so the loop has to run again. False if everything is fine.</returns>
	public bool Review(ExportControl? control)
	{
		if (experiment is { } last)
		{
			List<string> broken = [.. last.Compiled.Where(assembly => loop.Assemblies.GetErrors(assembly).Count > 0)];
			if (broken.Count > 0)
			{
				experiment = null;
				EndBadly(last, accused => broken.Contains(accused.Cause.Assembly) || broken.Contains(accused.Method.Assembly));
				return true;
			}
		}
		if (loop.GiveBack())
		{
			TakeBackIn(loop.Assemblies.Failing);
			return true;
		}
		if (HasFailed || check is null || !Compare(check, control))
		{
			return false;
		}

		if (experiment is { } tried)
		{
			experiment = null;
			if (tried.IsSuspicion)
			{
				List<Accusation> wrong = [.. tried.Accused.Where(accused => IsDifferent(accused.Method))];
				innocent.UnionWith(wrong.Select(accused => GetIdentity(accused.Method, accused.Cause)));
				if (wrong.Count == tried.Accused.Count)
				{
					// It was not that repair.
					loop.Restore(tried.State);
					return true;
				}
			}
			Dictionary<string, int> losses = CountLosses();
			HashSet<string> costly = [.. tried.Accused
				.GroupBy(accused => accused.Cause.Target, StringComparer.Ordinal)
				.Where(file => losses.GetValueOrDefault(file.Key) > tried.Losses.GetValueOrDefault(file.Key) + file.DistinctBy(accused => accused.Method).Count())
				.Select(file => file.Key)];
			if (costly.Count > 0)
			{
				EndBadly(tried, accused => costly.Contains(accused.Cause.Target));
				return true;
			}
		}
		return TakeBackGuilty();
	}

	/// <summary>
	/// A method that was emptied because of a repair which the assembly needs has its code again when the assembly does not compile for other
	/// reasons. Then that repair must not stay either.
	/// </summary>
	private void TakeBackIn(IReadOnlyList<string> assemblies)
	{
		foreach ((MethodKey method, ScriptChange cause) in emptied.Where(method => assemblies.Contains(method.Method.Assembly)).ToList())
		{
			loop.TakeBack(cause);
			emptied.Remove((method, cause));
		}
	}

	/// <summary>
	/// Goes back to the moment before something was taken back, and empties the methods where that was no good idea. The others are accused again
	/// after the next comparison.
	/// </summary>
	private void EndBadly(Experiment last, Predicate<Accusation> isBad)
	{
		loop.Restore(last.State);
		foreach (Accusation accused in last.Accused.Where(accused => last.IsSuspicion ? !innocent.Contains(GetIdentity(accused.Method, accused.Cause)) : isBad.Invoke(accused)))
		{
			Empty(accused.Method, accused.Cause);
		}
	}

	/// <summary>
	/// Counts for every file how much of the game is gone.
	/// </summary>
	private Dictionary<string, int> CountLosses()
	{
		return loop.Changes.Where(change => change.TakesAway).GroupBy(change => change.Target, StringComparer.Ordinal).ToDictionary(file => file.Key, file => file.Sum(change => Math.Max(1, change.LostMethods.Count)), StringComparer.Ordinal);
	}

	private void Empty(MethodKey method, ScriptChange cause)
	{
		string? path = methods.FindFile(method);
		int owner = path is null ? method.Token : methods.FindOwner(method, path);
		if (path is not null && loop.Empty(method.Assembly, path, owner, cause))
		{
			emptied.Add((method, cause));
		}
		else
		{
			// Errors are better than code that does something else.
			Logger.Warning(LogCategory.Export, $"{stubs.GetName(method.Assembly, method.Token)} could not be emptied, so {cause.Repair} is taken back in {cause.Target}.");
			loop.TakeBack(cause);
		}
	}

	/// <returns>Whether there was one.</returns>
	private bool TakeBackGuilty()
	{
		List<Accusation> guilty = [];
		List<Accusation> suspects = [];
		List<MethodLogic> unexplained = [];
		HashSet<MethodKey> doubtful = [];
		foreach (string assembly in answers.Keys.Order(StringComparer.Ordinal))
		{
			IReadOnlySet<int> replaced = GetReplaced(assembly);
			HashSet<int> same = [.. GetResults(assembly).Where(method => method.Result is LogicResult.Same or LogicResult.SameWhereCompared && !replaced.Contains(method.Key.Token)).Select(method => method.Key.Token)];
			List<(ScriptChange Change, IReadOnlySet<int> Methods)> changes = [.. loop.Changes
				.Where(change => change.Assembly == assembly && !change.TakesAway)
				.Select(change => (change, methods.AddGenerated(assembly, change.Methods)))];
			foreach (MethodLogic method in GetResults(assembly).Where(method => (IsDifferent(method) || HasSeenDifference(method)) && !replaced.Contains(method.Key.Token)))
			{
				// A method without a token is a new one that gets a call which went somewhere else before.
				ScriptChange? direct = method.Key.Token == 0
					? changes.FindLast(change => change.Change.Level is RepairLevel.Declaration && change.Change.Names.Contains(GetSimpleName(method.Method))).Change
					: changes.FindLast(change => change.Methods.Contains(method.Key.Token)).Change;
				if (HasSeenDifference(method))
				{
					// Nobody knows if it does the same. A real repair stays, and the report says that it only compiles.
					if (direct is null)
					{
						doubtful.Add(method.Key);
					}
					else if (direct.Message.Code is CompilerMessage.NoError && HasSettled(assembly, changes.FindLast(change => change.Change == direct).Methods, same))
					{
						// The same place has a method and the ones that the compiler makes for it, such as a lambda. Taking the repair back
						// for this one would take the right code away from the other.
						unclear.Add(method.Key);
					}
					else if (direct.Message.Code is CompilerMessage.NoError)
					{
						Logger.Info(LogCategory.Export, $"{method.Method} is not shown to do the same after {direct.Repair}: {method.Detail}");
						guilty.Add(new Accusation(method.Key, method.Method, direct));
					}
				}
				else if (direct is not null)
				{
					Logger.Info(LogCategory.Export, $"{method.Method} does something else after {direct.Repair}: {method.Detail}");
					guilty.Add(new Accusation(method.Key, method.Method, direct));
				}
				else if (FindSuspect(method) is { } possible)
				{
					suspects.Add(new Accusation(method.Key, method.Method, possible));
				}
				else
				{
					unexplained.Add(method);
				}
			}
		}

		if (guilty.Count > 0)
		{
			experiment = CreateExperiment(guilty, false);
			foreach (Accusation accused in guilty)
			{
				if (accused.Cause.Message.Code is CompilerMessage.NoError)
				{
					// It was no help. The file goes back, and the other methods in it can try again without this one.
					unclear.Add(accused.Method);
				}
				int count = takenBack.GetValueOrDefault((accused.Method, accused.Name)) + 1;
				takenBack[(accused.Method, accused.Name)] = count;
				loop.TakeBack(accused.Cause, count >= MaxExperiments);
			}
			return true;
		}
		// The compiler can understand something in another way than the game: because of an added declaration, or although nothing was repaired and
		// nothing is wrong with it.
		bool isClarified = false;
		foreach (MethodKey method in suspects.Select(accused => accused.Method).Concat(unexplained.Select(method => method.Key)).Concat(doubtful).Where(method => method.Token != 0 && !unclear.Contains(method)))
		{
			troubled.Add(method);
			bool isChanged = methods.FindFile(method) is { } path && loop.Clarify(method.Assembly, path, methods.FindOwner(method, path), FindDetail(method));
			isClarified |= isChanged;
			if (!isChanged && doubtful.Contains(method))
			{
				// Nothing can be written more exactly here, and the answer stays the same. Asking again only costs time.
				unclear.Add(method);
			}
		}
		if (isClarified)
		{
			return true;
		}
		if (suspects.Count > 0)
		{
			// One repair can be the reason for many methods, and one experiment answers that for all of them.
			ScriptChange cause = suspects[0].Cause;
			List<Accusation> accusations = [.. suspects.Where(accused => accused.Cause == cause)];
			Logger.Info(LogCategory.Export, $"{accusations[0].Name} and {accusations.Count - 1} others do something else, and {cause.Repair} in {cause.Target} could be the reason.");
			if (++experiments > MaxSuspects)
			{
				foreach (Accusation accused in accusations)
				{
					Empty(accused.Method, accused.Cause);
				}
			}
			else
			{
				experiment = CreateExperiment(accusations, true);
				loop.TakeBack(cause);
			}
			return true;
		}
		foreach (MethodLogic method in unexplained)
		{
			Logger.Info(LogCategory.Export, $"{method.Method} does something else, although no repair changed it: {method.Detail}");
		}
		return false;
	}

	/// <summary>
	/// Whether a repair without an error has settled one of its methods: it was different or doubtful when it was written more exactly, and now
	/// it does the same.
	/// </summary>
	private bool HasSettled(string assembly, IReadOnlySet<int> methods, HashSet<int> same)
	{
		return methods.Any(token => same.Contains(token) && troubled.Contains(new MethodKey(assembly, token)));
	}

	private string? FindDetail(MethodKey key) => GetResults(key.Assembly).FirstOrDefault(method => method.Key == key)?.Detail;

	private Experiment CreateExperiment(IReadOnlyList<Accusation> accused, bool isSuspicion)
	{
		return new Experiment(loop.Save(), CountLosses(), [.. loop.Assemblies.Names.Where(name => loop.Assemblies.GetLibrary(name) is not null)], accused, isSuspicion);
	}

	/// <summary>
	/// The name of a method or property without everything around it: <c>Width</c> for <c>System.Int32 Game.Gate::get_Width()</c>.
	/// </summary>
	private static string GetSimpleName(string fullName)
	{
		string name = fullName[(fullName.LastIndexOf("::", StringComparison.Ordinal) is int start and >= 0 ? start + 2 : 0)..].Split('(')[0].Split('<')[0];
		name = name[(name.LastIndexOf('.') + 1)..];
		string? prefix = AccessorPrefixes.FirstOrDefault(prefix => name.StartsWith(prefix, StringComparison.Ordinal));
		return prefix is null ? name : name[prefix.Length..];
	}

	/// <summary>
	/// Finds a repair that gave another meaning to a name which the source of the method has.
	/// </summary>
	private ScriptChange? FindSuspect(MethodLogic method)
	{
		string assembly = method.Key.Assembly;
		List<ScriptChange> possible = [.. loop.Changes.Where(change => change.Names.Count > 0
			&& !change.TakesAway
			// A new member can take the calls away from the one of a base type, and that can be in an assembly further down.
			&& (change.Assembly == assembly || Uses(assembly, change.Assembly) || Uses(change.Assembly, assembly))
			&& !innocent.Contains(GetIdentity(method.Key, change)))];
		if (possible.Count == 0 || methods.FindFile(method.Key) is not { } path)
		{
			return null;
		}
		HashSet<string> names = methods.FindNames(method.Key, path);
		// An alias only counts in its own file.
		return possible.LastOrDefault(change => change.Names.Overlaps(names)
			? change.Level is RepairLevel.Declaration || change.Target == path && methods.DependsOnAlias(method.Key, path, change.Names)
			: change.Level is RepairLevel.Declaration && methods.CanCallOperator(method.Key, path, change));
	}

	private bool Compare(ILogicCheck comparison, ExportControl? control)
	{
		List<LogicQuestion> questions = [];
		// Unity can put scripts into an assembly that the game does not have, for example those in a folder with the name Editor.
		foreach (string assembly in loop.Assemblies.Names.Where(name => libraries.Find(name) is not null))
		{
			int build = loop.Assemblies.GetBuild(assembly);
			if (loop.Assemblies.GetLibrary(assembly) is { } library && !(answers.TryGetValue(assembly, out Answer? answer) && answer.Build == build))
			{
				questions.Add(CreateQuestion(assembly, library));
			}
		}
		if (questions.Count == 0)
		{
			return true;
		}
		control?.SetPhase("Comparing the methods with the ones before the repair");
		control?.Checkpoint();
		try
		{
			ILookup<string, MethodLogic> results = comparison.Check(questions, control).ToLookup(result => result.Key.Assembly, StringComparer.Ordinal);
			foreach (LogicQuestion question in questions)
			{
				answers[question.Assembly] = new Answer(loop.Assemblies.GetBuild(question.Assembly), [.. results[question.Assembly]]);
			}
			return true;
		}
		catch (Exception exception) when (SkippableFailure.IsSkippable(exception))
		{
			Logger.Error(LogCategory.Export, "The repaired methods could not be compared with the ones before the repair.", exception);
			HasFailed = true;
			return false;
		}
	}

	private LogicQuestion CreateQuestion(string assembly, string library)
	{
		HashSet<string> targets = [.. loop.Changes.Where(change => change.Assembly == assembly).Select(change => change.Target)];
		HashSet<int> touched = [.. sources.Opened.Where(file => targets.Contains(file.Path)).SelectMany(file => file.Methods)];
		Dictionary<int, RepairEffect> effects = [];
		foreach (ScriptChange change in loop.Changes.Where(change => change.Assembly == assembly && change.Effect is RepairEffect.ClearsStructure or RepairEffect.CallsBaseConstructor))
		{
			foreach (int method in change.Methods)
			{
				effects[method] = change.Effect;
			}
		}
		return new LogicQuestion(assembly, library, stubs.Get(assembly), touched, GetReplaced(assembly), effects);
	}

	private bool Uses(string assembly, string other)
	{
		return compiler.Project.Assemblies.FirstOrDefault(a => a.Name == assembly)?.References.Contains(other) is true;
	}

	private bool IsDifferent(MethodKey key) => GetResults(key.Assembly).Any(method => method.Key == key && IsDifferent(method));

	private static bool IsDifferent(MethodLogic method) => method.Result is LogicResult.Different or LogicResult.Missing;

	/// <summary>
	/// Whether the comparison saw a difference in a method, but could not decide because of a call that it cannot follow.
	/// </summary>
	private static bool HasSeenDifference(MethodLogic method) => method.Result is LogicResult.NotComparable && BodyComparer.HasSeenDifference(method.Detail);

	private static (MethodKey Method, string Repair, string Target, string Description) GetIdentity(MethodKey method, ScriptChange change)
	{
		return (method, change.Repair, change.Target, change.Description);
	}

	/// <param name="Build">The build of the assembly that was compared.</param>
	/// <param name="Methods">The answers.</param>
	private sealed record Answer(int Build, IReadOnlyList<MethodLogic> Methods);

	/// <param name="State">Everything from before.</param>
	/// <param name="Losses">How much was gone in every file.</param>
	/// <param name="Compiled">The assemblies that compiled before.</param>
	/// <param name="Accused">The methods that did something else, and the repairs that were taken back because of that.</param>
	/// <param name="IsSuspicion">Whether it is only one repair at another place, which could be innocent.</param>
	private sealed record Experiment(LoopState State, IReadOnlyDictionary<string, int> Losses, IReadOnlyList<string> Compiled, IReadOnlyList<Accusation> Accused, bool IsSuspicion);

	/// <param name="Method">The method that does something else.</param>
	/// <param name="Name">Its full name. New methods have no token, so only this tells them apart.</param>
	/// <param name="Cause">The repair that is the reason, or could be.</param>
	private sealed record Accusation(MethodKey Method, string Name, ScriptChange Cause);
}
