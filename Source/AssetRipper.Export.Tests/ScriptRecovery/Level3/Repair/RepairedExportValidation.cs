using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Comparison;
using System.Diagnostics;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Repair;

/// <summary>
/// Checks that the methods of a game still do the same after its export was repaired until it compiles.
/// </summary>
/// <remarks>
/// An export with 0 errors is worth nothing if its code was emptied to get there. So every method gets one verdict, see
/// <see cref="RepairVerdict"/>. These environment variables say where everything is:
/// <list type="bullet">
/// <item><c>ASSETRIPPER_REPAIR_BEFORE</c>: the folder with the recovered assemblies from before the repair and <c>methods.tsv</c>, see
/// <see cref="RecoveredMethods"/>.</item>
/// <item><c>ASSETRIPPER_REPAIR_EXPORTED</c>: the folder with the assemblies as the export has them, <c>AuxiliaryFiles/GameAssemblies</c>.</item>
/// <item><c>ASSETRIPPER_REPAIR_SCRIPTS</c>: the folders with one folder of repaired scripts per assembly, separated by a semicolon.</item>
/// <item><c>ASSETRIPPER_REPAIR_REPORT</c>: the file <c>RepairReport.json</c> of the export, which says what was emptied or removed, see <see cref="RepairList"/>.</item>
/// <item><c>ASSETRIPPER_REPAIR_REVIEWED</c>: optional, the different methods that somebody has read, see <see cref="ReviewedMethods"/>.</item>
/// <item><c>ASSETRIPPER_UNITY_DATA</c>: the folder <c>Editor/Data</c> of the editor whose compiler and libraries are used.</item>
/// <item><c>ASSETRIPPER_REPAIR_OUTPUT</c>: a folder for the results. Compiled assemblies in it are used again if they are newer than the scripts.</item>
/// <item><c>WORKERS</c>: optional, the number of threads.</item>
/// <item><c>ASSETRIPPER_RUNS</c>: optional, how often each undecided method runs, or 0 if nothing runs.</item>
/// <item><c>ASSETRIPPER_ASSEMBLIES</c> and <c>ASSETRIPPER_METHOD</c>: optional, only these assemblies and only methods with this text in their names.</item>
/// </list>
/// The code of a game can end the process or hang. Then the test has to start again, and goes on behind the method.
/// </remarks>
internal class RepairedExportValidation
{
	private const string Requirements = "Needs a repaired export of an IL2CPP game. Set ASSETRIPPER_REPAIR_BEFORE, ASSETRIPPER_REPAIR_EXPORTED, ASSETRIPPER_REPAIR_SCRIPTS, ASSETRIPPER_REPAIR_REPORT, "
		+ "ASSETRIPPER_UNITY_DATA and ASSETRIPPER_REPAIR_OUTPUT.";

	[Test]
	[Explicit]
	public async Task RepairedScriptsDoWhatTheRecoveredBodiesDo()
	{
		string before = GetInput("ASSETRIPPER_REPAIR_BEFORE");
		string exported = GetInput("ASSETRIPPER_REPAIR_EXPORTED");
		string[] scripts = GetInput("ASSETRIPPER_REPAIR_SCRIPTS").Split(';');
		string output = GetInput("ASSETRIPPER_REPAIR_OUTPUT");
		Stopwatch watch = Stopwatch.StartNew();
		StreamWriter log = File.CreateText(Path.Combine(output, "log.txt"));
		log.AutoFlush = true;

		UnityScriptCompiler compiler = new(GetInput("ASSETRIPPER_UNITY_DATA"));
		IReadOnlyList<ScriptAssembly> assemblies = ScriptAssembly.Sort(ScriptAssembly.Find(scripts));
		CompiledProject project = new(compiler, assemblies, exported, Path.Combine(output, "compiled"));
		IReadOnlyList<string> errors = await project.Compile(Log);
		Log($"{assemblies.Count} assemblies compiled, {errors.Count} errors");
		await File.WriteAllLinesAsync(Path.Combine(output, "errors.txt"), errors);
		await Assert.That(errors).IsEmpty();

		using ComparisonCache cache = new(Path.Combine(output, "cache.tsv"));
		RepairComparison comparison = new(new ManagedFolder(before), new ManagedFolder(exported), new ManagedFolder(project.Folder),
			new RecoveredMethods(File.ReadLines(Path.Combine(before, "methods.tsv"))), RepairList.Read(GetInput("ASSETRIPPER_REPAIR_REPORT")), assemblies.Select(a => a.Name).ToHashSet(StringComparer.Ordinal), cache);
		Log($"loaded, {comparison.Names.Count} names changed, {comparison.Names.Added.Count} methods added, {comparison.Names.Problems.Count} problems, {comparison.GeneratedNames.Pairs.Count} members of the compiler, {comparison.GeneratedNames.Copies} copies, {comparison.GeneratedNames.Unclear.Count} unclear");
		await File.WriteAllLinesAsync(Path.Combine(output, "names.txt"), comparison.Names.Problems.Concat(comparison.Names.Added.Select(m => $"added: {m.DeclaringModule?.Assembly?.Name} {m.FullName}")).Concat(comparison.GeneratedNames.Unclear.Select(m => $"unclear: {m}")));

		string? filter = Environment.GetEnvironmentVariable("ASSETRIPPER_METHOD");
		int workers = int.TryParse(Environment.GetEnvironmentVariable("WORKERS"), out int number) ? number : Environment.ProcessorCount;
		int runs = int.TryParse(Environment.GetEnvironmentVariable("ASSETRIPPER_RUNS"), out int wanted) ? wanted : 30;
		string[]? only = Environment.GetEnvironmentVariable("ASSETRIPPER_ASSEMBLIES")?.Split(',');
		foreach (ScriptAssembly assembly in assemblies.Where(a => only is null || only.Contains(a.Name)))
		{
			comparison.Compare(comparison.Recovered.Modules.Single(m => m.Assembly!.Name == assembly.Name), workers, filter);
			Log($"{assembly.Name}: {Summarize(comparison.Results.Where(r => r.Assembly == assembly.Name))}");
		}

		comparison.FindUsersOfGeneratedMembers();
		await WriteVerdicts();

		DeclarationComparison declarations = new(comparison.Recovered.Model, comparison.Compiled.Model, assemblies.Select(a => a.Name).ToHashSet(StringComparer.Ordinal), comparison.IsInList, comparison.GeneratedNames.Pairs);
		foreach (ScriptAssembly assembly in assemblies.Where(a => filter is null && (only is null || only.Contains(a.Name))))
		{
			declarations.Compare(comparison.Recovered.Modules.Single(m => m.Assembly!.Name == assembly.Name));
		}
		Log($"declarations of {declarations.Types} types, targets of {declarations.Calls} virtual calls: {declarations.Differences.Count} different, without runs: {Summarize(comparison.Results)}");
		await File.WriteAllLinesAsync(Path.Combine(output, "declarations.txt"), declarations.Differences);

		using RunJournal journal = new(Path.Combine(output, "runs.tsv"), Environment.FailFast);
		RepairRuns runner = new(comparison, journal, project.Folder, runs, TimeSpan.FromSeconds(2)) { Listener = Log };
		foreach (ScriptAssembly assembly in assemblies.Where(a => runs != 0 && (only is null || only.Contains(a.Name))))
		{
			runner.Run(comparison.Recovered.Modules.Single(m => m.Assembly!.Name == assembly.Name).Assembly!);
			Log($"after the runs of {assembly.Name}: {Summarize(comparison.Results.Where(r => r.Assembly == assembly.Name))}");
			await WriteVerdicts();
		}

		await File.WriteAllLinesAsync(Path.Combine(output, "slowest.txt"), comparison.Slowest.Take(200).Select(s => $"{s.Time.TotalSeconds:F1} s {s.Method}"));
		await File.WriteAllLinesAsync(Path.Combine(output, "losses.txt"), comparison.DescribeLosses());
		Log($"all: {Summarize(comparison.Results)}");

		string? reviews = Environment.GetEnvironmentVariable("ASSETRIPPER_REPAIR_REVIEWED");
		ReviewedMethods reviewed = new(File.Exists(reviews) ? File.ReadLines(reviews) : []);
		MethodDefinition[] different = [.. comparison.Open.Keys.Where(m => comparison.GetVerdict(m) is RepairVerdict.Different)];
		MethodDefinition[] unread = [.. different.Where(m => reviewed.Find(comparison.GetKey(m)) is null)];
		Log($"{different.Length} different, {unread.Length} of them not read yet");
		await File.WriteAllLinesAsync(Path.Combine(output, "different.tsv"), different.Select(m => $"{comparison.GetKey(m)}\t{m.DeclaringModule!.Assembly!.Name} {m.FullName}\t{reviewed.Find(comparison.GetKey(m)) ?? $"NOT READ: {comparison.GetDetail(m)}"}"));
		using (Assert.Multiple())
		{
			await Assert.That(unread.Select(m => m.FullName)).IsEmpty();
			await Assert.That(comparison.Results.Where(r => r.Verdict is RepairVerdict.Lost)).IsEmpty();
			await Assert.That(declarations.Differences).IsEmpty();
		}

		async Task WriteVerdicts()
		{
			await File.WriteAllLinesAsync(Path.Combine(output, "verdicts.tsv"), comparison.Results.Select(r => $"{r.Assembly}\t{r.Verdict}\t{r.Method}\t{r.OldName}\t{r.Detail?.ReplaceLineEndings(" ").Replace('\t', ' ')}"));
			await File.WriteAllLinesAsync(Path.Combine(output, "open.txt"), comparison.Open.SelectMany(o => (string[])
			[
				$"{comparison.GetVerdict(o.Key)} {o.Value.Result} {comparison.GetKey(o.Key)} {o.Key.DeclaringModule!.Assembly!.Name} {o.Key.FullName}: {comparison.GetDetail(o.Key)}", $"    recovered: {Describe(o.Key.CilMethodBody!)}", $"    compiled:  {Describe(o.Value.Compiled)}",
			]));
		}

		void Log(string text)
		{
			string line = $"{watch.Elapsed.TotalSeconds,6:F0} s  {text}";
			log.WriteLine(line);
			TestContext.Current?.Output.WriteLine(line);
		}
	}

	private static string Summarize(IEnumerable<MethodResult> results)
	{
		return string.Join(", ", results.GroupBy(r => r.Verdict).OrderBy(g => g.Key).Select(g => $"{g.Key} {g.Count()}"));
	}

	private static string Describe(CilMethodBody body)
	{
		return string.Join(" ; ", body.Instructions.Select(i => i.ToString()));
	}

	private static string GetInput(string name)
	{
		string? value = Environment.GetEnvironmentVariable(name);
		Skip.Unless(!string.IsNullOrEmpty(value), Requirements);
		return value!;
	}
}
