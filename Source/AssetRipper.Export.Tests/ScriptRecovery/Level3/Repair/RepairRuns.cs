using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Execution;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Repair;

/// <summary>
/// Runs the methods that a <see cref="RepairComparison"/> could not decide: the compiled script against the recovered body.
/// </summary>
/// <remarks>
/// The code of the game has no way out of the test, see <see cref="Sandbox"/>. An iterator runs from the method that creates it, because
/// two compilers can number its states in different ways.
/// </remarks>
/// <param name="comparison">The comparison.</param>
/// <param name="journal">Remembers the results.</param>
/// <param name="folder">The folder with the compiled scripts and everything that they need.</param>
/// <param name="runs">How often to run each method.</param>
/// <param name="timeLimit">The time for all runs of one method.</param>
internal sealed class RepairRuns(RepairComparison comparison, RunJournal journal, string folder, int runs, TimeSpan timeLimit)
{
	private const int CalleeDepth = 3;

	/// <summary>
	/// Gets each difference at once, or null.
	/// </summary>
	public Action<string>? Listener { get; init; }

	/// <summary>
	/// The methods that took the longest time.
	/// </summary>
	public List<(TimeSpan Time, string Method)> Slowest { get; } = [];

	/// <summary>
	/// Runs the undecided methods of an assembly and changes their verdicts.
	/// </summary>
	public void Run(AssemblyDefinition assembly)
	{
		MethodDefinition[] open = [.. comparison.Open.Keys.Where(m => m.DeclaringModule!.Assembly == assembly)];
		// The bodies that take the place of the compiled ones when a method runs.
		Dictionary<MethodDefinition, MethodDefinition[]> parts = [];
		Dictionary<MethodDefinition, MethodDefinition> starts = [];
		foreach (MethodDefinition method in open)
		{
			MethodDefinition start = SourceNames.FindIterators(method.DeclaringType!).FirstOrDefault(comparison.IsRecovered) ?? method;
			starts.Add(method, start);
			parts[start] = start == method ? [method] : [start, .. method.DeclaringType!.Methods.Where(comparison.IsRecovered)];
		}
		Dictionary<MethodDefinition, string> keys = parts.ToDictionary(p => p.Key, p => string.Concat(p.Value.Select(GetKey)));
		Dictionary<MethodDefinition, CilMethodBody> bodies = [];
		foreach (MethodDefinition part in parts.Where(p => journal.Find(keys[p.Key]) is null).SelectMany(p => p.Value))
		{
			bodies[part] = part.CilMethodBody!;
		}

		string failure = "nothing recovered creates it";
		if (bodies.Count > 0)
		{
			failure = Run(assembly, bodies, keys) ?? failure;
			// A difference can come from a method that another one calls, or from a run that was stopped in only one of the versions. So it
			// has to come back in an assembly in which nothing else is replaced and nothing has run before.
			Dictionary<MethodDefinition, CilMethodBody> again = [];
			foreach (MethodDefinition part in parts.Where(p => journal.Find(keys[p.Key])?.Verdict is ExecutionVerdict.Different && p.Value.All(bodies.ContainsKey)).SelectMany(p => p.Value))
			{
				again[part] = part.CilMethodBody!;
			}
			if (again.Count > 0 && again.Count < bodies.Count)
			{
				Listener?.Invoke($"{assembly.Name}: {again.Count} different ones once more");
				Run(assembly, again, keys);
			}
		}
		foreach (MethodDefinition method in open)
		{
			(ExecutionVerdict verdict, string note) = journal.Find(keys[starts[method]]) ?? (ExecutionVerdict.NeverStarted, failure);
			Decide(method, verdict, note);
		}

		string GetKey(MethodDefinition method)
		{
			return ComparisonCache.GetKey(method, method.CilMethodBody!, comparison.Open.TryGetValue(method, out (CilMethodBody Compiled, BodyComparison) known) ? known.Compiled : method.CilMethodBody!);
		}
	}

	/// <summary>
	/// Runs methods with other bodies and writes the results down.
	/// </summary>
	/// <returns>Why the assembly does not run, or null.</returns>
	private string? Run(AssemblyDefinition assembly, Dictionary<MethodDefinition, CilMethodBody> bodies, Dictionary<MethodDefinition, string> keys)
	{
		BodyExecution execution = new(comparison.Recovered.Model, folder, runs, timeLimit)
		{
			IsClosed = true,
			Listener = Listener,
			Started = m => journal.Start(keys[m], m.FullName),
			Finished = (m, verdict, note) => journal.Finish(keys[m], verdict, note),
		};
		try
		{
			execution.Run(assembly, bodies.GetValueOrDefault, m => SourceNames.IsStateMachine(m.DeclaringType!));
		}
		catch (Exception exception)
		{
			// An assembly that cannot be loaded says nothing about its methods.
			string failure = $"the assembly does not run: {exception.GetType().Name}: {exception.Message}";
			Listener?.Invoke($"{assembly.Name}: {failure}");
			return failure;
		}
		foreach ((MethodDefinition method, ExecutionVerdict verdict, string note) in execution.Unproven.Where(u => u.Verdict is ExecutionVerdict.NotMoved && keys.ContainsKey(u.Method)))
		{
			journal.Finish(keys[method], verdict, note);
		}
		// A body that leaves the wrong number of values never runs.
		foreach (MethodDefinition method in keys.Keys.Where(m => bodies.ContainsKey(m) && journal.Find(keys[m]) is null))
		{
			if (execution.Different.TryGetValue(method.FullName, out string? difference))
			{
				journal.Finish(keys[method], ExecutionVerdict.Different, difference);
			}
		}
		Slowest.AddRange(execution.Slowest);
		return null;
	}

	private void Decide(MethodDefinition method, ExecutionVerdict verdict, string note)
	{
		BodyComparison before = comparison.Open[method].Result;
		string text = $"{comparison.GetDetail(method)} | {verdict}: {note}";
		switch (verdict)
		{
			case ExecutionVerdict.TheSame:
				comparison.Decide(method, RepairVerdict.EqualOnAllRuns, text);
				break;
			case ExecutionVerdict.Different:
				comparison.Decide(method, RepairVerdict.Different, text);
				break;
			case ExecutionVerdict.PartlyTheSame when before is not BodyComparison.Different:
				comparison.Decide(method, RepairVerdict.EqualWhereCompared, text);
				break;
			default:
				if (before is BodyComparison.Undecided && FindReason(comparison.Open[method].Compiled) is { } reason)
				{
					comparison.Decide(method, RepairVerdict.NotRun, $"it uses {reason} | {text}");
				}
				else
				{
					comparison.Decide(method, comparison.GetVerdict(method), text);
				}
				break;
		}
	}

	/// <summary>
	/// What stops a method in the sandbox, or null.
	/// </summary>
	private static string? FindReason(CilMethodBody body)
	{
		HashSet<MethodDefinition> known = [];
		List<CilMethodBody> level = [body];
		for (int depth = 0; depth <= CalleeDepth && level.Count > 0; depth++)
		{
			List<CilMethodBody> next = [];
			foreach (object? operand in level.SelectMany(b => b.Instructions).Select(i => i.Operand))
			{
				if (Sandbox.FindReason(operand) is { } reason)
				{
					return reason;
				}
				if (operand is MethodDefinition { CilMethodBody: { } callee } definition && known.Add(definition))
				{
					next.Add(callee);
				}
			}
			level = next;
		}
		return null;
	}
}
