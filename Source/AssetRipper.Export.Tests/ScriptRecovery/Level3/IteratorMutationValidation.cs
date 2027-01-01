using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Execution;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Mutation;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Comparison;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.StateMachines;
using System.Text;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3;

/// <summary>
/// Makes mistakes in the <c>MoveNext</c> of real iterators and looks for one that is printed as <c>yield return</c> although such a source does
/// something else.
/// </summary>
/// <remarks>
/// The proof is about the IL. That the decompiler may put <c>yield return</c> back is only decided by <see cref="IteratorFinisher"/>, and
/// there is no other checker behind it. So whatever it lets through is printed, compiled and run next to the changed IL. Here, a change
/// that makes a difference is as good as any other one: the source only has to do the same. It needs only the assemblies of a Mono build,
/// in <c>ASSETRIPPER_MONO_MANAGED</c>. The other variables are those of <see cref="MutationValidation"/>, and
/// <c>ASSETRIPPER_CHANGE</c> is a part of the description of a change.
/// <para>
/// This looks for gaps and is no gate: it fails for everything that somebody has to read, such as a change after which the source does not
/// compile.
/// </para>
/// </remarks>
internal class IteratorMutationValidation
{
	private const string Scripts = "Assembly-CSharp";

	[Test]
	[Explicit]
	public async Task TheSourceDoesWhatTheChangedIteratorDoes()
	{
		string? managed = Environment.GetEnvironmentVariable("ASSETRIPPER_MONO_MANAGED");
		string? output = Environment.GetEnvironmentVariable("ASSETRIPPER_ISIL_OUTPUT");
		string? version = Environment.GetEnvironmentVariable("ASSETRIPPER_ISIL_VERSION");
		Skip.Unless(!string.IsNullOrEmpty(managed) && !string.IsNullOrEmpty(output) && !string.IsNullOrEmpty(version), "Needs the assemblies of a Mono build. " + GameBuild.Requirements);
		int limit = GetNumber("ASSETRIPPER_MUTANTS", 300);
		int rounds = GetNumber("ASSETRIPPER_ROUNDS", 5);
		int seed = GetNumber("ASSETRIPPER_SEED", 1);
		Dictionary<string, List<string>> accepted = FindAccepted(managed!, limit, seed, out int refused);

		StringBuilder details = new();
		List<string> problems = [];
		int ran = 0;
		for (int round = 0; round < rounds; round++)
		{
			Dictionary<string, string> chosen = accepted.Where(a => round < a.Value.Count).ToDictionary(a => a.Key, a => a.Value[round], StringComparer.Ordinal);
			await Run(chosen);
		}

		string summary = $"{accepted.Count} iterators, {refused} changes refused, {accepted.Values.Sum(a => a.Count)} accepted, {ran} of them printed and run, {problems.Count} problems";
		File.WriteAllLines(output!, [summary, .. problems, details.ToString(), .. accepted.SelectMany(a => a.Value.Select(d => $"Accepted: {a.Key}: {d}"))]);
		TestContext.Current?.Output.WriteLine(summary);
		using (Assert.Multiple())
		{
			await Assert.That(problems).IsEmpty();
			await Assert.That(ran).IsGreaterThan(0);
		}

		// If the source of all of them together has an error, the halves show which one it is.
		async Task Run(Dictionary<string, string> chosen)
		{
			if (chosen.Count == 0)
			{
				return;
			}
			List<string> errors = await Execute(managed!, version!, chosen, problems, details);
			if (errors.Count == 0)
			{
				ran += chosen.Count;
			}
			else if (chosen.Count == 1)
			{
				problems.Add($"No source: {chosen.First().Key}: {chosen.First().Value}: {string.Join("; ", errors.Take(3))}");
			}
			else
			{
				await Run(chosen.Take(chosen.Count / 2).ToDictionary(StringComparer.Ordinal));
				await Run(chosen.Skip(chosen.Count / 2).ToDictionary(StringComparer.Ordinal));
			}
		}
	}

	/// <summary>
	/// The changes of each iterator after which it still looks like one.
	/// </summary>
	private static Dictionary<string, List<string>> FindAccepted(string managed, int limit, int seed, out int refused)
	{
		Dictionary<string, List<string>> result = new(StringComparer.Ordinal);
		ManagedFolder folder = new(managed);
		BodyMutator mutator = new(folder.Model);
		BodyComparer comparer = new(folder.Model, folder.Model);
		string? change = Environment.GetEnvironmentVariable("ASSETRIPPER_CHANGE");
		refused = 0;
		foreach (IteratorClass iterator in GetIterators(folder))
		{
			(MethodDefinition Method, Mutant Mutant)[] mutants = [.. GetParts(iterator).SelectMany(p => GetMutants(folder.Model, mutator, p).Select(m => (p, m))).Where(m => change is null || Describe(m).Contains(change, StringComparison.Ordinal))];
			new Random(seed + mutants.Length).Shuffle(mutants);
			List<string> descriptions = [];
			foreach ((MethodDefinition Method, Mutant Mutant) mutant in mutants.Take(limit))
			{
				CilMethodBody original = mutant.Method.CilMethodBody!;
				if (mutant.Mutant.Body.Write() is { } changed && IsAccepted(iterator, mutant.Method, changed) && IsValid(comparer, folder.Model.GetManagedMethod(mutant.Method), changed))
				{
					descriptions.Add(Describe(mutant));
				}
				else
				{
					refused++;
				}
				if (mutant.Method.CilMethodBody != original)
				{
					mutant.Method.CilMethodBody = original;
				}
			}
			result.Add(iterator.Start.FullName, descriptions);
		}
		return result;
	}

	/// <summary>
	/// The methods of an iterator that have code of the source: that of the values, and that of the <c>finally</c> blocks, which
	/// <c>Dispose</c> also runs.
	/// </summary>
	private static IEnumerable<MethodDefinition> GetParts(IteratorClass iterator)
	{
		return iterator.Type.Methods.Where(m => m.CilMethodBody is not null && (m == iterator.MoveNext || m.Name!.Value.EndsWith("Dispose", StringComparison.Ordinal) || m.Name.Value.Contains("Finally", StringComparison.Ordinal)));
	}

	/// <summary>
	/// The changes of a method. A new <c>throw</c> of a value that was thrown away is not one of them: the value is mostly no exception, which
	/// has no source. The proof never lets that through, because no machine code does it, but the comparison here does not look at the type.
	/// </summary>
	private static IEnumerable<Mutant> GetMutants(ManagedModel model, BodyMutator mutator, MethodDefinition method)
	{
		return mutator.GetAll(MutableBody.Read(model.GetManagedMethod(method), method.CilMethodBody!)).Where(m => !m.Description.EndsWith("pop -> throw", StringComparison.Ordinal));
	}

	private static string Describe((MethodDefinition Method, Mutant Mutant) mutant)
	{
		return $"{mutant.Method.Name}: {mutant.Mutant.Description}";
	}

	private static bool IsAccepted(IteratorClass iterator, MethodDefinition method, CilMethodBody changed)
	{
		if (method.CilMethodBody != changed)
		{
			method.CilMethodBody = changed;
		}
		try
		{
			changed.ComputeMaxStack();
			return IteratorFlow.FindProblem(iterator, out _) is null;
		}
		catch (Exception exception) when (exception is not OutOfMemoryException)
		{
			return false;
		}
	}

	/// <summary>
	/// Whether the comparison understands a body. The engine never writes one that is not valid, such as a division of two objects, and the
	/// decompiler can make anything of it.
	/// </summary>
	private static bool IsValid(BodyComparer comparer, ManagedMethod method, CilMethodBody body)
	{
		return comparer.CompareMeaning(method, body, body, out _) is BodyComparison.Identical or BodyComparison.Equivalent or BodyComparison.EquivalentOnSomePaths;
	}

	/// <summary>
	/// The iterators of the scripts that are printed with <c>yield return</c>.
	/// </summary>
	private static List<IteratorClass> GetIterators(ManagedFolder folder)
	{
		string? filter = Environment.GetEnvironmentVariable("ASSETRIPPER_METHOD");
		List<IteratorClass> result = [];
		foreach (MethodDefinition method in folder.Modules.Single(m => m.Assembly!.Name == Scripts).GetAllTypes().SelectMany(t => t.Methods))
		{
			if ((filter is null || method.FullName.Contains(filter, StringComparison.Ordinal)) && IteratorClass.Find(method) is { } iterator && IsAccepted(iterator, iterator.MoveNext, iterator.MoveNext.CilMethodBody!))
			{
				result.Add(iterator);
			}
		}
		return result;
	}

	/// <summary>
	/// Changes some iterators, prints the scripts, compiles them and runs both.
	/// </summary>
	/// <returns>What is wrong with the source.</returns>
	private static async Task<List<string>> Execute(string managed, string version, Dictionary<string, string> chosen, List<string> problems, StringBuilder details)
	{
		string folder = Path.Combine(Path.GetTempPath(), "AssetRipperTests", $"{nameof(IteratorMutationValidation)}_{Guid.NewGuid():N}");
		string changed = Path.Combine(folder, "changed");
		string compiled = Path.Combine(folder, "compiled");
		Directory.CreateDirectory(changed);
		Directory.CreateDirectory(compiled);
		try
		{
			foreach (string file in Directory.EnumerateFiles(managed, "*.dll"))
			{
				File.Copy(file, Path.Combine(changed, Path.GetFileName(file)));
			}
			ManagedFolder game = new(managed);
			BodyMutator mutator = new(game.Model);
			HashSet<MethodDefinition> parts = [];
			HashSet<MethodDefinition> starts = [];
			foreach (IteratorClass iterator in GetIterators(game).Where(i => chosen.ContainsKey(i.Start.FullName)))
			{
				(MethodDefinition method, Mutant mutant) = GetParts(iterator).SelectMany(p => GetMutants(game.Model, mutator, p).Select(m => (p, m))).First(m => Describe(m) == chosen[iterator.Start.FullName]);
				method.CilMethodBody = mutant.Body.Write();
				IteratorFinisher.Finish(iterator.Start, _ => true, out _);
				starts.Add(iterator.Start);
				parts.UnionWith(iterator.Type.Methods);
			}
			AssemblyDefinition scripts = game.Modules.Single(m => m.Assembly!.Name == Scripts).Assembly!;
			scripts.ManifestModule!.Write(Path.Combine(changed, $"{Scripts}.dll"));

			List<string> errors = [];
			await SourceValidation.Compile(version, managed, game.Modules.Select(m => m.Assembly!), [scripts], folder, compiled, errors);
			if (errors.Count > 0)
			{
				return errors;
			}
			BuildComparison comparison = new(game.Model, new ManagedFolder(compiled));
			BodyExecution execution = new(game.Model, changed, GetNumber("ASSETRIPPER_RUNS", 60), TimeSpan.FromSeconds(5));
			execution.Run(scripts, m => starts.Contains(m) || parts.Contains(m) ? comparison.FindBody(m) : null, parts.Contains);
			problems.AddRange(execution.Different.Select(d => $"Different: {d.Key}: {chosen.GetValueOrDefault(d.Key)}: {d.Value}"));
			details.AppendLine(execution.GetSummary());
			execution.Unproven.ForEach(u => details.AppendLine($"{u.Verdict}: {u.Method.FullName}: {chosen.GetValueOrDefault(u.Method.FullName)}: {u.Note}"));
			return [];
		}
		finally
		{
			Directory.Delete(folder, true);
		}
	}

	private static int GetNumber(string name, int standard)
	{
		return int.TryParse(Environment.GetEnvironmentVariable(name), out int number) ? number : standard;
	}
}
