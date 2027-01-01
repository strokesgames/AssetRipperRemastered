using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Comparison;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using System.Diagnostics;
using System.Runtime.ExceptionServices;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Execution;

/// <summary>
/// Runs other bodies for the methods of an assembly next to the original ones.
/// </summary>
/// <param name="model">The game with the recovered bodies.</param>
/// <param name="folder">The folder with the original assemblies, and with everything that they need except the class library.</param>
/// <param name="runs">How often to run each method.</param>
/// <param name="timeLimit">The time for all runs of one method.</param>
internal sealed class BodyExecution(ManagedModel model, string folder, int runs, TimeSpan timeLimit)
{
	private const int StackSize = 64 << 20;

	/// <summary>
	/// The number of methods for each result.
	/// </summary>
	public SortedDictionary<ExecutionVerdict, int> Results { get; } = [];

	/// <summary>
	/// The methods that do something else now, with the first difference.
	/// </summary>
	public SortedDictionary<string, string> Different { get; } = new(StringComparer.Ordinal);

	/// <summary>
	/// The methods that took the longest time.
	/// </summary>
	public IReadOnlyList<(TimeSpan Time, string Method)> Slowest { get; private set; } = [];

	/// <summary>
	/// Gets each difference at once, for runs that take long, or null.
	/// </summary>
	public Action<string>? Listener { get; init; }

	/// <summary>
	/// Gets each method before it runs, or null.
	/// </summary>
	public Action<MethodDefinition>? Started { get; init; }

	/// <summary>
	/// Gets each method with the result of its runs, or null.
	/// </summary>
	public Action<MethodDefinition, ExecutionVerdict, string>? Finished { get; init; }

	/// <summary>
	/// Whether the bodies are from a real game, whose code must not reach anything outside of the test, see <see cref="Sandbox"/>.
	/// </summary>
	public bool IsClosed { get; init; }

	/// <summary>
	/// The methods about which the runs say little or nothing.
	/// </summary>
	public List<(MethodDefinition Method, ExecutionVerdict Verdict, string Note)> Unproven { get; } = [];

	/// <summary>
	/// Runs the methods of an assembly.
	/// </summary>
	/// <param name="assembly">The assembly with the recovered bodies.</param>
	/// <param name="getBody">Gives the body that takes the place of the original one, or null for a method that stays as it is.</param>
	/// <param name="isPart">Whether a method only gets its body, because another method runs it. Null if none is.</param>
	public void Run(AssemblyDefinition assembly, Func<MethodDefinition, CilMethodBody?> getBody, Predicate<MethodDefinition>? isPart = null)
	{
		// Static constructors that call each other and recursive methods need more stack than a thread of the pool has.
		ExceptionDispatchInfo? failure = null;
		Thread thread = new(() =>
		{
			try
			{
				RunAll(assembly, getBody, isPart ?? (_ => false));
			}
			catch (Exception exception)
			{
				failure = ExceptionDispatchInfo.Capture(exception);
			}
		}, StackSize);
		thread.Start();
		thread.Join();
		failure?.Throw();
	}

	private void RunAll(AssemblyDefinition assembly, Func<MethodDefinition, CilMethodBody?> getBody, Predicate<MethodDefinition> isPart)
	{
		ModuleDefinition original = LoadOriginal(assembly, out _);
		ModuleDefinition changed = LoadOriginal(assembly, out MemberMap map);
		BodyTransplanter transplanter = new(changed);
		List<(MethodDefinition Method, MethodDefinition Counterpart)> methods = [];
		foreach (MethodDefinition method in assembly.Modules.SelectMany(m => m.GetAllTypes()).SelectMany(t => t.Methods))
		{
			if (getBody(method) is not { } body)
			{
				continue;
			}
			if (Find(map, method) is not { CilMethodBody: { } old } counterpart)
			{
				Add(method, ExecutionVerdict.NotMoved, "not in the original build");
				continue;
			}
			try
			{
				transplanter.Replace(counterpart, body);
				if (!isPart(method))
				{
					methods.Add((method, counterpart));
				}
			}
			catch (StackImbalanceException exception)
			{
				counterpart.CilMethodBody = old;
				Different[method.FullName] = exception.Message;
				Listener?.Invoke($"Different: {method.FullName}: {exception.Message}");
				Add(method, ExecutionVerdict.Different, exception.Message);
			}
			catch (InvalidOperationException exception)
			{
				counterpart.CilMethodBody = old;
				Add(method, ExecutionVerdict.NotMoved, exception.Message);
			}
		}

		ExecutionComparison comparison = new(original, changed, folder, timeLimit, isClosed: IsClosed);
		foreach (string failure in comparison.FindFailedTypes())
		{
			Different[failure] = "nothing that uses the type can be compared";
			Listener?.Invoke(failure);
		}
		foreach ((MethodDefinition method, MethodDefinition counterpart) in methods)
		{
			Started?.Invoke(method);
			Stopwatch watch = Stopwatch.StartNew();
			ExecutionResult result = comparison.Compare(counterpart, runs);
			if (result.Difference is not null)
			{
				Different[method.FullName] = result.Difference;
				Listener?.Invoke($"Different: {method.FullName}: {result.Difference}");
			}
			Slowest = [.. Slowest.Append((watch.Elapsed, method.FullName)).OrderByDescending(s => s.Item1).Take(5)];
			string note = $"{result.Finished} runs finished, {result.Thrown} of them with an exception, {result.Unfinished} stopped, {result.Unsupported} without values, never ran: original {Describe(result.FirstMissing)}, recovered {Describe(result.SecondMissing)}";
			Add(method, result.Verdict, note);
			Finished?.Invoke(method, result.Verdict, result.Difference ?? note);
		}
	}

	/// <summary>
	/// The results in one line.
	/// </summary>
	public string GetSummary()
	{
		return $"{runs} runs: {string.Join(", ", Results.Select(r => $"{r.Key} {r.Value}"))}";
	}

	private static string Describe(int[] blocks)
	{
		return blocks.Length == 0 ? "nothing" : string.Join(" ", blocks.Select(b => $"IL_{b:X4}"));
	}

	private void Add(MethodDefinition method, ExecutionVerdict verdict, string note)
	{
		Results[verdict] = Results.GetValueOrDefault(verdict) + 1;
		if (verdict is not (ExecutionVerdict.TheSame or ExecutionVerdict.Different))
		{
			Unproven.Add((method, verdict, note));
		}
	}

	private ModuleDefinition LoadOriginal(AssemblyDefinition assembly, out MemberMap map)
	{
		ManagedFolder original = new(folder);
		map = new MemberMap(original.Model);
		return original.Modules.Single(m => m.Assembly?.Name == assembly.Name);
	}

	private MethodDefinition? Find(MemberMap map, MethodDefinition method)
	{
		try
		{
			return map.Find(model.GetManagedMethod(method))?.Definition;
		}
		catch (StubException)
		{
			// The signature has something that the model does not know, such as a function pointer.
			return null;
		}
	}
}
