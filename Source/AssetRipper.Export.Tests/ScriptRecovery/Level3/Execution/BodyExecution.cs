using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using System.Diagnostics;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Execution;

/// <summary>
/// Runs all recovered bodies of an assembly next to the original ones.
/// </summary>
/// <param name="model">The game with the recovered bodies.</param>
/// <param name="folder">The folder with the original assemblies, and with everything that they need except the class library.</param>
/// <param name="runs">How often to run each method.</param>
internal sealed class BodyExecution(ManagedModel model, string folder, int runs)
{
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
	/// The methods about which the runs say little or nothing.
	/// </summary>
	public List<(MethodDefinition Method, ExecutionVerdict Verdict, string Note)> Unproven { get; } = [];

	/// <summary>
	/// Runs the methods of an assembly.
	/// </summary>
	/// <param name="assembly">The assembly with the recovered bodies.</param>
	/// <param name="filter">A part of the names of the methods to run, or null for all of them.</param>
	public void Run(AssemblyDefinition assembly, string? filter)
	{
		ModuleDefinition original = LoadOriginal(assembly, out _);
		ModuleDefinition changed = LoadOriginal(assembly, out MemberMap map);
		BodyTransplanter transplanter = new(changed);
		List<(MethodDefinition Method, MethodDefinition Counterpart)> methods = [];
		foreach (MethodDefinition method in assembly.Modules.SelectMany(m => m.GetAllTypes()).SelectMany(t => t.Methods))
		{
			if (!Level3OutputFormat.TryGetRecoveredBody(method, out _))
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
				transplanter.Replace(counterpart, method.CilMethodBody!);
				methods.Add((method, counterpart));
			}
			catch (InvalidOperationException exception)
			{
				counterpart.CilMethodBody = old;
				Add(method, ExecutionVerdict.NotMoved, exception.Message);
			}
		}

		ExecutionComparison comparison = new(original, changed, folder);
		foreach ((MethodDefinition method, MethodDefinition counterpart) in methods.Where(m => filter is null || m.Method.FullName.Contains(filter, StringComparison.Ordinal)))
		{
			Stopwatch watch = Stopwatch.StartNew();
			ExecutionResult result = comparison.Compare(counterpart, runs);
			if (result.Difference is not null)
			{
				Different[method.FullName] = result.Difference;
			}
			Slowest = [.. Slowest.Append((watch.Elapsed, method.FullName)).OrderByDescending(s => s.Item1).Take(5)];
			Add(method, result.Verdict, $"{result.Finished} runs finished, {result.Thrown} of them with an exception, {result.Unfinished} stopped, {result.Unsupported} without values, never ran: original {Describe(result.FirstMissing)}, recovered {Describe(result.SecondMissing)}");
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
