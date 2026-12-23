using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Execution;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Mutation;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using System.Collections.Concurrent;
using Cpp2IlApi = Cpp2IL.Core.Cpp2IlApi;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3;

/// <summary>
/// Makes mistakes in the bodies of a real game and looks for one that the checker accepts although the body does something else.
/// </summary>
/// <remarks>
/// Many changes make no difference, such as another order of the operands of an addition. So whatever the checker accepts runs next to the
/// original body. <c>ASSETRIPPER_MUTANTS</c> is the number of changes per method, <c>ASSETRIPPER_ROUNDS</c> the number of accepted ones that
/// run, <c>ASSETRIPPER_SEED</c> chooses them, and <c>ASSETRIPPER_METHOD</c> is a part of the names of the methods.
/// <para>
/// This looks for gaps and is no gate: it fails for everything that somebody has to read. For example, no rule says what a <c>float</c>
/// outside of the range of a <c>byte</c> becomes, so <c>conv.i4</c> for <c>conv.u1</c> is right in the game and something else here.
/// </para>
/// </remarks>
internal class MutationValidation
{
	/// <summary>
	/// The number of changes that share the terms of one lifted method. After that there would be too many.
	/// </summary>
	private const int GroupSize = 25;

	[Test]
	[Explicit]
	[NotInParallel(nameof(Cpp2IlApi))]
	public async Task NoAcceptedChangeMakesADifference()
	{
		GameBuild build = GameBuild.Load();
		EngineParts engine = new(build);
		int limit = GetNumber("ASSETRIPPER_MUTANTS", 120);
		int rounds = GetNumber("ASSETRIPPER_ROUNDS", 8);
		int seed = GetNumber("ASSETRIPPER_SEED", 1);
		string? filter = Environment.GetEnvironmentVariable("ASSETRIPPER_METHOD");
		ConcurrentDictionary<MethodDefinition, List<Mutant>> accepted = new();
		ConcurrentDictionary<string, int> refusals = new(StringComparer.Ordinal);
		AssemblyDefinition[] assemblies = [.. build.Assemblies.Where(a => Level3OutputFormat.IsGameAssembly(a.Name))];
		MethodDefinition[] methods = [.. assemblies.SelectMany(a => a.Modules).SelectMany(m => m.GetAllTypes()).SelectMany(t => t.Methods)
			.Where(m => Level3OutputFormat.TryGetRecoveredBody(m, out _) && (filter is null || m.FullName.Contains(filter, StringComparison.Ordinal)))];
		ParallelOptions options = new();
		options.MaxDegreeOfParallelism = 6;
		Parallel.ForEach(methods, options, method =>
		{
			if (FindAccepted(engine, method, limit, seed, refusals) is { Count: > 0 } mutants)
			{
				accepted[method] = mutants;
			}
		});

		List<string> different = [];
		List<string> known = [];
		SortedDictionary<ExecutionVerdict, int> results = [];
		List<string> open = [];
		for (int round = 0; round < rounds; round++)
		{
			Dictionary<MethodDefinition, (Mutant Mutant, CilMethodBody Body)> chosen = [];
			foreach ((MethodDefinition method, List<Mutant> mutants) in accepted)
			{
				if (round < mutants.Count && mutants[round].Body.Write() is { } body)
				{
					chosen.Add(method, (mutants[round], body));
				}
			}
			if (chosen.Count == 0)
			{
				break;
			}
			BodyExecution execution = new(build.Model, build.OriginalFolder, GetNumber("ASSETRIPPER_RUNS", 40), TimeSpan.FromSeconds(4));
			foreach (AssemblyDefinition assembly in assemblies)
			{
				execution.Run(assembly, m => chosen.TryGetValue(m, out (Mutant Mutant, CilMethodBody Body) found) ? found.Body : null);
			}
			// Every assembly has some methods with the same names.
			Dictionary<string, Mutant> names = chosen.GroupBy(c => c.Key.FullName, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First().Value.Mutant, StringComparer.Ordinal);
			foreach ((string name, string difference) in execution.Different)
			{
				// Without a change, these are different, too. So the runs say nothing about the change, and somebody has to read it.
				(ExecutionValidation.KnownDifferences.ContainsKey(name) ? known : different).Add($"{name}: {names.GetValueOrDefault(name)?.Description}: {difference}");
			}
			open.AddRange(execution.Unproven.Select(u => $"{u.Verdict}: {u.Method.FullName}: {names[u.Method.FullName].Description}: {u.Note}"));
			foreach ((ExecutionVerdict verdict, int count) in execution.Results)
			{
				results[verdict] = results.GetValueOrDefault(verdict) + count;
			}
		}

		string summary = $"Unity {build.Version}, {methods.Length} bodies, {refusals.Values.Sum()} changes refused, {accepted.Values.Sum(m => m.Count)} accepted. Of these: {string.Join(", ", results.Select(r => $"{r.Key} {r.Value}"))}";
		File.WriteAllLines(build.Output, [summary, .. refusals.OrderByDescending(r => r.Value).Select(r => $"  {r.Value} {r.Key}"), .. different.Select(d => $"Different: {d}"), .. known.Select(d => $"Different without the change, too: {d}"), .. open,
			.. accepted.OrderBy(a => a.Key.FullName, StringComparer.Ordinal).SelectMany(a => a.Value.Select(m => $"Accepted: {a.Key.FullName}: {m.Description}"))]);
		TestContext.Current?.Output.WriteLine(summary);
		using (Assert.Multiple())
		{
			await Assert.That(different).IsEmpty();
			await Assert.That(refusals).IsNotEmpty();
		}
	}

	/// <summary>
	/// The changes of one body that the checker does not notice.
	/// </summary>
	private static List<Mutant> FindAccepted(EngineParts engine, MethodDefinition method, int limit, int seed, ConcurrentDictionary<string, int> refusals)
	{
		List<Mutant> accepted = [];
		if (engine.Generate(method) is not { } first)
		{
			refusals.AddOrUpdate("(no body from this engine alone)", 1, (_, n) => n + 1);
			return accepted;
		}
		int count = first.Body.Body.Instructions.Count;
		Mutant[] mutants = [.. new BodyMutator(engine.Model).GetAll(MutableBody.Read(first.Lifted.Method, first.Body.Body))];
		// The same choice each time, whatever the other methods do.
		Random random = new(seed + mutants.Length);
		random.Shuffle(mutants);
		foreach (Mutant[] group in mutants.Take(limit).Chunk(GroupSize))
		{
			if (engine.Generate(method) is not { } original)
			{
				break;
			}
			foreach (Mutant mutant in group)
			{
				string reason = engine.Check(original.Lifted, mutant, original.Body.Witness, count);
				if (reason.Length == 0)
				{
					accepted.Add(mutant);
				}
				else
				{
					refusals.AddOrUpdate(reason, 1, (_, n) => n + 1);
				}
			}
		}
		return accepted;
	}

	private static int GetNumber(string name, int standard)
	{
		return int.TryParse(Environment.GetEnvironmentVariable(name), out int number) ? number : standard;
	}
}
