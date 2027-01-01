using AssetRipper.Export.UnityProjects.ProjectRepair.Compilation;
using AssetRipper.Export.UnityProjects.ProjectRepair.Repairs;
using AssetRipper.Export.UnityProjects.ProjectRepair.Sources;
using AssetRipper.Import.Logging;
using ICSharpCode.Decompiler.CSharp;
using ICSharpCode.Decompiler.CSharp.Syntax;
using ICSharpCode.Decompiler.TypeSystem;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Loop;

/// <summary>
/// Compiles the scripts and repairs what the compiler reports, until there are no errors or nothing helps any more.
/// </summary>
/// <remarks>
/// <para>
/// In every round each assembly with errors gets the repairs of one <see cref="RepairLevel"/> only, the gentlest that fits anywhere in it.
/// The compiler shows errors in waves, and one cause makes many messages, so everything else can look different in the next round.
/// </para>
/// <para>
/// Nothing is taken away from an assembly while the game's own library stands in for another one with source. Such a library can show something
/// in another way than the compiled scripts do.
/// </para>
/// </remarks>
/// <param name="compiler">Compiles the scripts.</param>
/// <param name="repairs">All repairs. Those of the same level are tried in this order.</param>
/// <param name="context">What the repairs can ask.</param>
/// <param name="sources">Opens the scripts.</param>
/// <param name="files">The files of the project.</param>
internal sealed partial class RepairLoop(IScriptCompiler compiler, IReadOnlyList<IScriptRepair> repairs, IRepairContext context, ScriptSources sources, ProjectFiles files)
{
	/// <summary>
	/// How many rounds one call of <see cref="Run"/> may take.
	/// </summary>
	private const int MaxRounds = 30;

	private const string ScriptExtension = ".cs";

	private static readonly RepairLevel[] Levels = Enum.GetValues<RepairLevel>();

	private readonly Dictionary<string, FileHistory> histories = new(StringComparer.Ordinal);
	private readonly RepairAttempts attempts = new();
	private readonly ChangeList changes = new();
	private readonly HashSet<string> gentleOnly = new(StringComparer.Ordinal);
	private readonly HashSet<(string Assembly, int Method)> brokenMethods = [];
	private readonly SortedSet<string> foreignFiles = new(StringComparer.Ordinal);
	private readonly HashSet<CompilerMessage> waitingForPackages = [];
	private bool fits;

	/// <summary>
	/// The result of the last compilation.
	/// </summary>
	public CompiledAssemblies Assemblies { get; } = new(compiler);

	/// <summary>
	/// How often the scripts were compiled.
	/// </summary>
	public int Rounds { get; private set; }

	/// <summary>
	/// The repairs that are in effect.
	/// </summary>
	public IReadOnlyList<ScriptChange> Changes => changes.All;

	/// <summary>
	/// The methods that had an error at some time. A repair for the whole file can have helped them.
	/// </summary>
	public IReadOnlySet<(string Assembly, int Method)> BrokenMethods => brokenMethods;

	/// <summary>
	/// Files with errors that are not what the export wrote, so nothing in them was changed.
	/// </summary>
	public IReadOnlyCollection<string> ForeignFiles => foreignFiles;

	/// <summary>
	/// Whether the libraries of the packages are the real ones and not the stripped copies of the game.
	/// </summary>
	public bool HasRealPackages { get; private set; }

	/// <summary>
	/// The number of errors that have to do with packages which only Unity can fetch.
	/// </summary>
	public int WaitingForPackages => waitingForPackages.Count;

	/// <summary>
	/// Compiles and repairs until there are no errors or nothing helps any more. Afterwards the results belong to the files as they are.
	/// </summary>
	/// <param name="control">Pauses and cancels the work and gets its progress, or null.</param>
	/// <exception cref="ProjectRepairException">The scripts do not come from this game with these settings.</exception>
	public void Run(ExportControl? control)
	{
		int last = Rounds + MaxRounds;
		do
		{
			do
			{
				Rounds++;
				control?.SetPhase($"Compiling the scripts, round {Rounds}");
				control?.Checkpoint();
				Assemblies.Compile(control);
				Logger.Info(LogCategory.Export, $"Repair round {Rounds}: {Assemblies.ErrorCount} errors in {Assemblies.Failing.Count} assemblies");
			}
			while (Rounds < last && RepairErrors(control) || Assemblies.HasWork);
		}
		while (Assemblies.MarkOutdated());
	}

	/// <summary>
	/// Says that the compiler has the real libraries of the packages from now on, so errors with them count like all others.
	/// </summary>
	public void UseRealPackages()
	{
		HasRealPackages = true;
		gentleOnly.Clear();
	}

	/// <summary>
	/// Takes back every repair that took something away from an assembly which has errors anyway, so nothing is lost for nothing.
	/// </summary>
	/// <returns>Whether there was one, so that the scripts have to be compiled again.</returns>
	public bool GiveBack()
	{
		bool found = false;
		foreach (string assembly in Assemblies.Failing)
		{
			gentleOnly.Add(assembly);
			foreach (IGrouping<string, ScriptChange> file in changes.All.Where(change => change.Assembly == assembly && change.TakesAway).GroupBy(change => change.Target).ToList())
			{
				ReturnTo(file.Key, file.Min(change => change.Round));
				found = true;
			}
		}
		return found;
	}

	/// <summary>
	/// Takes back a repair because it changed what the code does. The same one is not tried there again.
	/// </summary>
	/// <param name="change">The repair.</param>
	/// <param name="isLast">Whether only repairs may follow at this member that take its code away.</param>
	public void TakeBack(ScriptChange change, bool isLast = false)
	{
		if (changes.All.Contains(change))
		{
			Logger.Info(LogCategory.Export, $"{change.Repair} is taken back in {change.Target}: {change.Member} would do something else.");
			ReturnTo(change.Target, change.Round);
		}
		attempts.BarForMember(change, "the method did something else after it");
		if (isLast)
		{
			attempts.BarGentle(change.Place);
		}
	}

	/// <summary>
	/// Empties a method that nothing else can keep as it was.
	/// </summary>
	/// <param name="assembly">The assembly.</param>
	/// <param name="path">The script with the method.</param>
	/// <param name="method">The metadata token of the method.</param>
	/// <param name="cause">The repair that changes what the method does, and that the script needs.</param>
	/// <returns>Whether that worked.</returns>
	public bool Empty(string assembly, string path, int method, ScriptChange cause)
	{
		if (sources.Open(assembly, path).Script is not { } script || FindDeclaration(script, assembly, method) is not { } declaration)
		{
			return false;
		}
		AstNode node = declaration.Children.LastOrDefault(child => child is BlockStatement or Expression) ?? declaration;
		CompilerMessage message = cause.Message with { File = path, Line = node.StartLocation.Line, Column = node.StartLocation.Column };
		ErrorPlace place = ErrorPlace.Create(script, message, node, context);
		return RepairScript(assembly, [place], RepairLevel.Body, $"{cause.Repair} is needed here, but the method did something else after it.");
	}

	/// <summary>
	/// Writes a method more exactly, because the compiler understands something in it in another way than the game. No error says so.
	/// </summary>
	/// <param name="assembly">The assembly.</param>
	/// <param name="path">The script with the method.</param>
	/// <param name="method">The metadata token of the method.</param>
	/// <param name="difference">What the compiled method does in another way, or null if that is not known.</param>
	/// <returns>Whether something changed, so that the scripts have to be compiled again.</returns>
	public bool Clarify(string assembly, string path, int method, string? difference)
	{
		if (sources.Open(assembly, path).Script is not { } script || FindDeclaration(script, assembly, method) is not { } declaration)
		{
			return false;
		}
		string text = difference is null ? "It compiles, but not to what the game does." : $"It compiles, but not to what the game does: {difference}";
		List<ErrorPlace> places = [.. declaration.Descendants.Where(CanBeUnderstoodInAnotherWay)
			.Select(node => ErrorPlace.Create(script, new CompilerMessage(path, node.StartLocation.Line, node.StartLocation.Column, CompilerMessage.NoError, text), node, context))];
		return RepairScript(assembly, places, RepairLevel.Spelling, null);
	}

	/// <summary>
	/// Whether one of the repairs for <see cref="CompilerMessage.NoError"/> can know something about a node.
	/// </summary>
	public static bool CanBeUnderstoodInAnotherWay(AstNode node)
	{
		return node is InvocationExpression or ObjectCreateExpression
			or BinaryOperatorExpression { Operator: BinaryOperatorType.Subtract or BinaryOperatorType.Equality or BinaryOperatorType.InEquality }
			or AssignmentExpression { Operator: not AssignmentOperatorType.Assign, Parent: ExpressionStatement }
			or UnaryOperatorExpression { Parent: ExpressionStatement };
	}

	/// <summary>
	/// Remembers everything that was done.
	/// </summary>
	public LoopState Save()
	{
		return new LoopState(histories.ToDictionary(file => file.Key, file => file.Value.Save(), StringComparer.Ordinal), [.. changes.All], attempts.Save());
	}

	/// <summary>
	/// Goes back to what <see cref="Save"/> gave.
	/// </summary>
	public void Restore(LoopState state)
	{
		foreach (FileHistory history in histories.Values)
		{
			string text = history.Text;
			if (state.Files.TryGetValue(history.Path, out FileHistory.SavedFile? saved))
			{
				history.Restore(saved);
			}
			else
			{
				history.ReturnTo(0);
			}
			if (history.Text != text)
			{
				Store(history);
			}
		}
		changes.Reset(state.Changes);
		attempts.Restore(state.Attempts);
	}

	/// <summary>
	/// Finds the declaration of a method. An accessor comes behind its property, which only has the method itself if it is written with an arrow.
	/// </summary>
	private static EntityDeclaration? FindDeclaration(OpenedScript script, string assembly, int method)
	{
		return script.Tree.Descendants.OfType<EntityDeclaration>()
			.LastOrDefault(node => node.GetSymbol() is IEntity symbol && MemberTokens.GetMethods(symbol, assembly).Contains(method));
	}

	private bool RepairErrors(ExportControl? control)
	{
		waitingForPackages.Clear();
		IReadOnlyList<string> failing = Assemblies.Failing;
		if (failing.Count == 0)
		{
			return false;
		}
		control?.SetPhase($"Repairing the scripts, round {Rounds}");
		sources.OpenAll(failing.SelectMany(assembly => Assemblies.GetErrors(assembly).Where(error => IsScript(error.File)).Select(error => (assembly, error.File!))), control);
		if (!fits)
		{
			fits = sources.FitToProject(compiler.Project, control);
			if (!fits)
			{
				throw new ProjectRepairException("No script of the project is what this game gives with the current settings. The project was exported with other settings, or from another game. Export it again, then repair it.");
			}
		}

		bool changed = false;
		foreach (string assembly in failing)
		{
			control?.Checkpoint();
			changed |= RepairAssembly(assembly, !gentleOnly.Contains(assembly) && Assemblies.GetStandIns(assembly).Count == 0);
		}
		if (changed || Assemblies.HasWork)
		{
			return changed;
		}

		// All of them wait for each other. The one that needs the fewest others goes on alone.
		foreach (string assembly in failing
			.Where(assembly => !gentleOnly.Contains(assembly) && Assemblies.GetStandIns(assembly).Count > 0)
			.OrderBy(assembly => Assemblies.GetStandIns(assembly).Count)
			.ThenBy(assembly => assembly, StringComparer.Ordinal))
		{
			if (RepairAssembly(assembly, true))
			{
				return true;
			}
		}
		return false;
	}

	private bool RepairAssembly(string assembly, bool mayTakeAway)
	{
		List<ErrorPlace> places = [];
		foreach (CompilerMessage error in Assemblies.GetErrors(assembly).Where(error => IsScript(error.File)))
		{
			ScriptFile file = sources.Open(assembly, error.File!);
			if (file.State is ScriptFileState.Changed or ScriptFileState.Unknown)
			{
				foreignFiles.Add(file.Path);
			}
			else if (file.Script is not null && ErrorPlace.Find(file.Script, error, context) is { } place)
			{
				places.Add(place);
				brokenMethods.UnionWith(place.Methods.Select(method => (assembly, method)));
			}
		}

		bool takenBack = false;
		foreach (ErrorPlace place in places)
		{
			if (changes.FindUseless(place.Key, place.Repair.Message, place.MemberNode) is { } useless)
			{
				TakeBackUseless(useless, "the error stayed");
				takenBack = true;
			}
		}
		if (takenBack)
		{
			return true;
		}

		List<List<ErrorPlace>> scripts = [.. places.GroupBy(place => place.Repair.Script).Select(script => script.ToList())];
		foreach (RepairLevel level in Levels)
		{
			if (level is RepairLevel.Body && !HasRealPackages)
			{
				// The game's copy of a package lacks what the game does not use, so the error can be gone with the real one.
				waitingForPackages.UnionWith(scripts.SelectMany(script => script).Where(place => place.Uses(compiler.Project.Packages)).Select(place => place.Repair.Message));
			}
			if (level >= RepairLevel.Body && !mayTakeAway)
			{
				return false;
			}
			if (level is RepairLevel.Body && TakeBackDetours(scripts.SelectMany(script => script).Where(place => !waitingForPackages.Contains(place.Repair.Message))))
			{
				return true;
			}
			bool changed = false;
			foreach (List<ErrorPlace> script in scripts)
			{
				changed |= RepairScript(assembly, script, level, null);
			}
			if (level is RepairLevel.Part)
			{
				changed |= RemoveAssemblyAttributes(assembly);
			}
			if (changed)
			{
				return true;
			}
		}
		return false;
	}

	/// <summary>
	/// Before a method loses its body, the gentle repairs at the same statement are taken back, because the new error can come from them. Another
	/// one may do better, and if not, the comment has the code as it was recovered.
	/// </summary>
	private bool TakeBackDetours(IEnumerable<ErrorPlace> places)
	{
		bool found = false;
		foreach (ErrorPlace place in places)
		{
			if (changes.FindGentle(place.Key, place.MemberNode) is { } detour)
			{
				TakeBackUseless(detour, $"it led to {place.Repair.Message.Code}");
				found = true;
			}
		}
		return found;
	}

	private void TakeBackUseless(ScriptChange change, string reason)
	{
		ReturnTo(change.Target, change.Round);
		attempts.BarUseless(change, reason);
	}

	private void ReturnTo(string target, int round)
	{
		changes.RemoveSince(target, round);
		FileHistory history = histories[target];
		history.ReturnTo(round);
		Store(history);
	}

	private void Store(FileHistory history)
	{
		sources.Store(history.Path, history.Text);
		if (history.Assembly is not null && IsScript(history.Path))
		{
			Assemblies.MarkChanged(history.Assembly);
		}
		else
		{
			Assemblies.MarkProjectChanged(history.Assembly);
		}
	}

	private static bool IsScript(string? path) => path?.EndsWith(ScriptExtension, StringComparison.OrdinalIgnoreCase) is true;
}
