using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using LibCpp2IL.Metadata;
using System.Diagnostics;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emulation;

/// <summary>
/// Runs the methods of an assembly next to their machine code and counts the results.
/// </summary>
/// <param name="game">The game.</param>
/// <param name="runs">How often to run each method, each time with other values.</param>
/// <param name="createGame">Creates the game again when the old one is full, or null.</param>
internal sealed class EmulationRun(WitnessGame game, int runs, Func<WitnessGame>? createGame = null)
{
	private const int MaximumInstances = 4;

	/// <summary>
	/// What the witness says about one method.
	/// </summary>
	/// <param name="Method">The method.</param>
	/// <param name="Result">The runs, or null if there is nothing to compare.</param>
	/// <param name="Note">Which version of a generic method it was, or why there is nothing to compare.</param>
	/// <param name="Time">How long it took.</param>
	internal sealed record Entry(MethodDefinition Method, WitnessResult? Result, string Note, TimeSpan Time)
	{
		/// <summary>
		/// The result in one word.
		/// </summary>
		public string Verdict => Result?.Verdict.ToString() ?? "NothingToCompare";

		/// <summary>
		/// The result as a line of a table: verdict, assembly, method, numbers, difference, what was unknown, milliseconds.
		/// </summary>
		public override string ToString()
		{
			string numbers = Result is null ? "" : $"{Result.Finished} finished, {Result.Thrown} thrown, {Result.Stopped} stopped, IL {Result.Instructions - Result.Missing.Length}/{Result.Instructions}, jumps {Result.BothWays}/{Result.Jumps}";
			string unknown = Result is not { Unknown.Count: > 0 } ? "" : $"{string.Join("; ", Result.Unknown.OrderByDescending(u => u.Value).Select(u => $"{u.Value} {u.Key}"))}, last: {Result.LastUnknown}";
			string line = string.Join('\t', Verdict, Method.DeclaringModule?.Assembly?.Name, Method.FullName, numbers, $"{Note} {Result?.Difference ?? Result?.OtherOrder}".Trim(), unknown, $"{Time.TotalMilliseconds:F0}");
			return line.Replace("\r", "\\r", StringComparison.Ordinal).Replace("\n", "\\n", StringComparison.Ordinal);
		}
	}

	/// <summary>
	/// Prepares a game that takes over, or null.
	/// </summary>
	public Action<WitnessGame>? Prepare { get; set; }

	/// <summary>
	/// The number of methods for each result.
	/// </summary>
	public SortedDictionary<string, int> Verdicts { get; } = new(StringComparer.Ordinal);

	/// <summary>
	/// The number of methods that cannot be compared, for each reason.
	/// </summary>
	public Dictionary<string, int> Reasons { get; } = new(StringComparer.Ordinal);

	/// <summary>
	/// Runs the methods of a module.
	/// </summary>
	/// <param name="module">The module with the IL code.</param>
	/// <param name="isWanted">Chooses the methods.</param>
	public IEnumerable<Entry> Run(ModuleDefinition module, Predicate<MethodDefinition> isWanted)
	{
		foreach (MethodDefinition method in module.GetAllTypes().SelectMany(t => t.Methods).Where(m => m.CilMethodBody is not null && isWanted(m)))
		{
			if (game.Structures.IsNearlyFull && createGame is not null)
			{
				game = createGame.Invoke();
				Prepare?.Invoke(game);
			}
			Entry entry = Run(method);
			Verdicts[entry.Verdict] = Verdicts.GetValueOrDefault(entry.Verdict) + 1;
			if (entry.Result is { Verdict: WitnessVerdict.NotPossible } result)
			{
				string reason = result.Unknown.MaxBy(u => u.Value).Key;
				Reasons[reason] = Reasons.GetValueOrDefault(reason) + 1;
			}
			yield return entry;
		}
	}

	/// <summary>
	/// Runs one method. A generic one runs with each choice of arguments that has its own machine code, and the worst result counts.
	/// </summary>
	/// <param name="method">The method.</param>
	/// <param name="body">Other code for it, or null for its own.</param>
	public Entry Run(MethodDefinition method, CilMethodBody? body = null)
	{
		Stopwatch watch = Stopwatch.StartNew();
		WitnessResult? worst = null;
		string note = "";
		try
		{
			WitnessMethod[] instances = FindInstances(method);
			if (instances.Length == 0)
			{
				note = "the game has no machine code for it";
			}
			foreach (WitnessMethod instance in instances)
			{
				WitnessResult result = game.Compare(instance, body ?? method.CilMethodBody!, runs);
				if (worst is null || GetRank(result.Verdict) > GetRank(worst.Verdict))
				{
					worst = result;
					note = instances.Length > 1 ? instance.ToString() : "";
				}
			}
		}
		catch (NotPossibleException exception)
		{
			worst ??= new WitnessResult();
			worst.Unknown.TryAdd(exception.Reason, 1);
		}
		catch (Exception exception) when (exception is not OutOfMemoryException)
		{
			// The witness itself has a mistake. That says nothing about the method, and the next one can still run.
			worst = new WitnessResult();
			worst.Unknown.Add($"a mistake of the witness: {exception.GetType().Name}", 1);
			note = $"{exception.Message} {exception.StackTrace?.Split('\n')[0].Trim()}";
			game.Restart();
		}
		return new Entry(method, worst, note, watch.Elapsed);
	}

	private WitnessMethod[] FindInstances(MethodDefinition method)
	{
		WitnessType owner = game.Types.Get(game.References.FindDefinition(method.DeclaringType!), []);
		Il2CppMethodDefinition? definition = game.References.FindIn(owner, method);
		return definition is null ? [] : [.. game.Instances.Find(definition).Take(MaximumInstances)];
	}

	/// <summary>
	/// The results in one line.
	/// </summary>
	public string GetSummary()
	{
		return $"{Verdicts.Values.Sum()} methods, {runs} runs: {string.Join(", ", Verdicts.OrderByDescending(v => v.Value).Select(v => $"{v.Key} {v.Value}"))}";
	}

	/// <summary>
	/// A version that says little must not hide one that says something bad.
	/// </summary>
	private static int GetRank(WitnessVerdict verdict)
	{
		return verdict switch
		{
			WitnessVerdict.Different => 6,
			WitnessVerdict.OtherOrder => 5,
			WitnessVerdict.AlwaysThrows => 4,
			WitnessVerdict.PartlyTheSame => 3,
			WitnessVerdict.TheSame => 2,
			WitnessVerdict.NeverFinished => 1,
			_ => 0,
		};
	}
}
