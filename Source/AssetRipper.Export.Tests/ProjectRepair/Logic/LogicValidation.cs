using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Mutation;
using AssetRipper.Export.UnityProjects.ProjectRepair.Logic;
using AssetRipper.Export.UnityProjects.ProjectRepair.Repairs;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using System.Diagnostics;
using System.Globalization;

namespace AssetRipper.Export.Tests.ProjectRepair.Logic;

/// <summary>
/// Runs the logic check on the scripts of a real game that an editor has compiled.
/// </summary>
/// <remarks>
/// These environment variables say where everything is:
/// <list type="bullet">
/// <item><c>ASSETRIPPER_LOGIC_GAME</c>: the folder with the assemblies of the game from before the repair.</item>
/// <item><c>ASSETRIPPER_LOGIC_SCRIPTS</c>: the folder with the compiled scripts.</item>
/// <item><c>ASSETRIPPER_UNITY_DATA</c>: the folder <c>Editor/Data</c> of the editor.</item>
/// <item><c>ASSETRIPPER_ASSEMBLIES</c>: the names of the assemblies with scripts, separated by a semicolon.</item>
/// <item><c>ASSETRIPPER_LOGIC_STUBS</c>: a file with a line for each method without code: the assembly, the full name and <c>Stub</c>, with tabs.</item>
/// <item><c>ASSETRIPPER_LOGIC_REPLACED</c>: optional, a file with a line for each method that the repair has emptied or removed: the assembly and the full name, with a tab.</item>
/// <item><c>ASSETRIPPER_LOGIC_OUTPUT</c>: a folder for the results.</item>
/// <item><c>WORKERS</c>: optional, the number of threads.</item>
/// <item><c>ASSETRIPPER_CHANGES</c>: optional, the number of methods to change, 200 if it is missing.</item>
/// </list>
/// </remarks>
internal class LogicValidation
{
	private const string Requirements = "Needs the compiled scripts of a repaired export. Set ASSETRIPPER_LOGIC_GAME, ASSETRIPPER_LOGIC_SCRIPTS, ASSETRIPPER_UNITY_DATA, ASSETRIPPER_ASSEMBLIES, "
		+ "ASSETRIPPER_LOGIC_STUBS and ASSETRIPPER_LOGIC_OUTPUT.";

	/// <summary>
	/// Parts of the descriptions of <see cref="BodyMutator"/>.
	/// </summary>
	private static readonly string[] HarmlessMistakes = ["exchange", "nop", "conv", "-> callvirt", "-> call ", "-> unbox.any", "repeat statement", "move statement", "handler"];

	private const int ShortestBody = 6;
	private const int Seed = 7;

	/// <summary>
	/// One of so many changes can do nothing, for example if it takes a local in place of another one with the same value.
	/// </summary>
	private const int LargestShareOfEqualChanges = 20;

	/// <summary>
	/// Writes down what the check says about the scripts as they are, and then about scripts in which some methods were changed on purpose.
	/// </summary>
	[Test]
	[Explicit]
	public async Task ChangesOfARealGameAreFoundAndNothingElse()
	{
		string game = GetInput("ASSETRIPPER_LOGIC_GAME");
		string scripts = GetInput("ASSETRIPPER_LOGIC_SCRIPTS");
		string editor = GetInput("ASSETRIPPER_UNITY_DATA");
		string[] assemblies = GetInput("ASSETRIPPER_ASSEMBLIES").Split(';');
		string output = GetInput("ASSETRIPPER_LOGIC_OUTPUT");
		ILookup<string, string> stubs = File.ReadLines(GetInput("ASSETRIPPER_LOGIC_STUBS")).Select(l => l.Split('\t')).Where(p => p[2] == "Stub").ToLookup(p => p[0], p => p[1], StringComparer.Ordinal);
		ILookup<string, string> replaced = (Environment.GetEnvironmentVariable("ASSETRIPPER_LOGIC_REPLACED") is { Length: > 0 } list ? File.ReadLines(list) : [])
			.Select(l => l.Split('\t')).ToLookup(p => p[0], p => p[1], StringComparer.Ordinal);
		int count = int.TryParse(Environment.GetEnvironmentVariable("ASSETRIPPER_CHANGES"), out int number) ? number : 200;

		LogicCheck check = new(CompiledWorld.FindClassLibrary(editor), CompiledWorld.FindEngineLibraries(editor), [], game);
		check.WorkerCount = int.TryParse(Environment.GetEnvironmentVariable("WORKERS"), out int workers) ? workers : 3;
		LogicQuestion[] questions = [.. assemblies.Select(a => CreateQuestion(game, scripts, a, stubs[a].ToHashSet(StringComparer.Ordinal), replaced[a].ToHashSet(StringComparer.Ordinal)))];
		Stopwatch watch = Stopwatch.StartNew();
		IReadOnlyList<MethodLogic> answers = check.Check(questions, null);
		List<string> log = [$"{watch.Elapsed.TotalSeconds:F0} s with {check.WorkerCount} threads: {Summarize(answers)}"];
		await File.WriteAllLinesAsync(Path.Combine(output, "answers.tsv"), answers.Where(a => a.Result is not (LogicResult.Same or LogicResult.EmptyBefore)).Select(Describe).Order(StringComparer.Ordinal));

		string changedFolder = Path.Combine(output, "changed");
		Directory.CreateDirectory(changedFolder);
		Dictionary<MethodKey, string> changes = Change(answers, new CompiledWorld(questions.Select(q => q.Library), [], CompiledWorld.FindClassLibrary(editor), CompiledWorld.FindEngineLibraries(editor), Directory.EnumerateFiles(game, "*.dll")), questions, changedFolder, count);
		watch.Restart();
		IReadOnlyList<MethodLogic> changed = check.Check([.. questions.Select(q => q with { Library = Path.Combine(changedFolder, $"{q.Assembly}.dll"), Touched = new HashSet<int>() })], null);
		log.Add($"{watch.Elapsed.TotalSeconds:F0} s for the second question: {Summarize(changed)}");
		MethodLogic[] looked = [.. changed.Where(a => changes.ContainsKey(a.Key))];
		log.Add($"{looked.Length} changed methods: {Summarize(looked)}");
		await File.WriteAllLinesAsync(Path.Combine(output, "changes.tsv"), looked.Select(a => $"{Describe(a)}\t{changes[a.Key]}").Order(StringComparer.Ordinal));
		await File.WriteAllLinesAsync(Path.Combine(output, "log.txt"), log);
		Directory.Delete(changedFolder, true);

		using (Assert.Multiple())
		{
			await Assert.That(answers.Where(a => a.Result is LogicResult.Different or LogicResult.Missing)).IsEmpty();
			await Assert.That(looked.Length).IsEqualTo(count);
			await Assert.That(looked.Count(a => a.Result is LogicResult.Same)).IsLessThanOrEqualTo(count / LargestShareOfEqualChanges).Because("somebody has to read them in changes.tsv");
		}
	}

	private static LogicQuestion CreateQuestion(string game, string scripts, string assembly, HashSet<string> stubs, HashSet<string> replaced)
	{
		ModuleDefinition module = ModuleDefinition.FromBytes(File.ReadAllBytes(Path.Combine(game, $"{assembly}.dll")));
		return new LogicQuestion(assembly, Path.Combine(scripts, $"{assembly}.dll"), GetTokens(stubs), new HashSet<int>(), GetTokens(replaced), new Dictionary<int, RepairEffect>());

		HashSet<int> GetTokens(HashSet<string> names)
		{
			return [.. module.GetAllTypes().SelectMany(t => t.Methods).Where(m => names.Contains(m.FullName)).Select(m => m.MetadataToken.ToInt32())];
		}
	}

	/// <summary>
	/// Copies the scripts and makes one mistake in some of the methods that were the same.
	/// </summary>
	private static Dictionary<MethodKey, string> Change(IReadOnlyList<MethodLogic> answers, CompiledWorld world, LogicQuestion[] questions, string output, int count)
	{
		Dictionary<MethodKey, string> result = [];
		ManagedModel model = world.Assemblies.Model;
		BodyMutator mutator = new(model);
		Dictionary<string, ModuleDefinition> modules = questions.ToDictionary(q => q.Assembly, q => world.Assemblies.Files[q.Library], StringComparer.Ordinal);
		Dictionary<(string, string), MethodDefinition> methods = [];
		foreach ((string name, ModuleDefinition module) in modules)
		{
			foreach (MethodDefinition method in module.GetAllTypes().SelectMany(t => t.Methods).Where(m => m.CilMethodBody is { } body && body.Instructions.Count >= ShortestBody && !m.FullName.Contains('<', StringComparison.Ordinal)))
			{
				methods.TryAdd((name, method.FullName), method);
			}
		}
		MethodLogic[] candidates = [.. answers.Where(a => a.Result is LogicResult.Same && methods.ContainsKey((a.Key.Assembly, a.Method)))];
		new Random(Seed).Shuffle(candidates);
		foreach (MethodLogic candidate in candidates)
		{
			if (result.Count == count)
			{
				break;
			}
			MethodDefinition method = methods[(candidate.Key.Assembly, candidate.Method)];
			try
			{
				MutableBody body = MutableBody.Read(model.GetManagedMethod(method), method.CilMethodBody!);
				Mutant[] mutants = [.. mutator.GetAll(body).Where(m => CanBeSeen(m.Description))];
				new Random(Seed + result.Count).Shuffle(mutants);
				foreach (Mutant mutant in mutants)
				{
					if (mutant.Body.Write() is not { } changed)
					{
						continue;
					}
					// What has to be on the stack at the end depends on the method.
					CilMethodBody original = method.CilMethodBody!;
					method.CilMethodBody = changed;
					if (IsValid(changed))
					{
						// A branch can go further now than its short form allows.
						changed.Instructions.ExpandMacros();
						result.Add(candidate.Key, mutant.Description);
						break;
					}
					method.CilMethodBody = original;
				}
			}
			catch (StubException)
			{
				// The method names something from another assembly.
			}
		}
		foreach ((string name, ModuleDefinition module) in modules)
		{
			module.Write(Path.Combine(output, $"{name}.dll"));
		}
		return result;
	}

	/// <summary>
	/// Whether a mistake is of a kind that nearly always does something else. Another order, a store that is repeated, another conversion or
	/// another kind of call often makes no difference, and no source has other blocks for the same handlers.
	/// </summary>
	private static bool CanBeSeen(string mistake)
	{
		if (HarmlessMistakes.Any(m => mistake.Contains(m, StringComparison.Ordinal)) || mistake.Contains(".un", StringComparison.Ordinal))
		{
			return false;
		}
		// A byte or a character only takes the lowest bits of a number.
		string[] parts = mistake.Split(' ');
		return parts is not [_, _, string before, "->", _, string after] || !long.TryParse(before, CultureInfo.InvariantCulture, out long a) || !long.TryParse(after, CultureInfo.InvariantCulture, out long b) || (a - b) % 256 != 0;
	}

	/// <summary>
	/// Whether the stack always has what the instructions take.
	/// </summary>
	private static bool IsValid(CilMethodBody body)
	{
		try
		{
			body.ComputeMaxStack();
			return true;
		}
		catch (StackImbalanceException)
		{
			return false;
		}
	}

	private static string Summarize(IEnumerable<MethodLogic> answers)
	{
		return string.Join(", ", answers.GroupBy(a => a.Result).OrderBy(g => g.Key).Select(g => $"{g.Key} {g.Count()}"));
	}

	private static string Describe(MethodLogic answer)
	{
		return $"{answer.Result}\t{answer.Key.Assembly}\t{answer.Key.Token:x8}\t{answer.Method}\t{answer.Detail?.ReplaceLineEndings(" ").Replace('\t', ' ')}";
	}

	/// <summary>
	/// Nearly everything with a span goes through a constructor of the class library that only throws, because the runtime has its own code for it.
	/// What comes after it has to be compared all the same. This only needs <c>ASSETRIPPER_UNITY_DATA</c>.
	/// </summary>
	[Test]
	[Explicit]
	public async Task TheClassLibraryOfAnEditorHidesNoChange()
	{
		if (Environment.GetEnvironmentVariable("ASSETRIPPER_UNITY_DATA") is not { Length: > 0 } editor)
		{
			Skip.Test("Set ASSETRIPPER_UNITY_DATA.");
			return;
		}
		(string Name, string Before, string After)[] changes =
		[
			("Branch", "int Branch(string s) { string[] p = s.Split('/'); if (total == p.Length) { return 1; } return 2; }", "int Branch(string s) { string[] p = s.Split('/'); if (total != p.Length) { return 1; } return 2; }"),
			("Separator", "string[] Separator(string s) { return s.Split(','); }", "string[] Separator(string s) { return s.Split(';'); }"),
			("Parse", "int Parse(string s) { return int.Parse(s, System.Globalization.NumberStyles.HexNumber); }", "int Parse(string s) { return int.Parse(s, System.Globalization.NumberStyles.Integer); }"),
			("Format", "string Format() { return total.ToString(\"D5\"); }", "string Format() { return total.ToString(\"D5!\"); }"),
			("Id", "System.Guid Id() { return new System.Guid(\"a\"); }", "System.Guid Id() { return new System.Guid(\"b\"); }"),
			("Start", "int Start(string s) { int n = 0; foreach (string p in s.Split('/')) { n += p.Length; } return n; }", "int Start(string s) { int n = 1; foreach (string p in s.Split('/')) { n += p.Length; } return n; }"),
			("Leave", "int Leave(string s) { int n = 0; foreach (string p in s.Split('/')) { if (p.Length == total) { break; } n++; } return n; }", "int Leave(string s) { int n = 0; foreach (string p in s.Split('/')) { if (p.Length == total) { continue; } n++; } return n; }"),
		];
		IReadOnlyList<string> library = CompiledWorld.FindClassLibrary(editor);
		string coreLibrary = library.Single(path => Path.GetFileName(path) == "mscorlib.dll");
		string folder = Path.Combine(Path.GetTempPath(), "AssetRipperTests", $"{nameof(LogicValidation)}_{Guid.NewGuid():N}");
		string game = Path.Combine(folder, "game");
		string scripts = Path.Combine(folder, "scripts");
		Directory.CreateDirectory(game);
		Directory.CreateDirectory(scripts);
		try
		{
			File.Copy(coreLibrary, Path.Combine(game, "mscorlib.dll"));
			foreach ((string output, IEnumerable<string> methods) in ((string, IEnumerable<string>)[])[(game, changes.Select(c => c.Before)), (scripts, changes.Select(c => c.After))])
			{
				string source = $"public class Unit {{ public static int total; {string.Join(' ', methods.Select(m => $"public {m}"))} }}";
				await Assert.That(await SourceCompiler.Compile(source, [coreLibrary], output, "Sample")).IsEmpty();
			}
			ModuleDefinition module = ModuleDefinition.FromBytes(await File.ReadAllBytesAsync(Path.Combine(game, "Sample.dll")));
			HashSet<int> tokens = [.. module.GetAllTypes().SelectMany(t => t.Methods).Select(m => m.MetadataToken.ToInt32())];
			LogicCheck check = new(library, [], [], game);
			IReadOnlyList<MethodLogic> answers = check.Check([new LogicQuestion("Sample", Path.Combine(scripts, "Sample.dll"), new HashSet<int>(), tokens, new HashSet<int>(), new Dictionary<int, RepairEffect>())], null);

			using (Assert.Multiple())
			{
				foreach ((string name, _, _) in changes)
				{
					MethodLogic answer = answers.Single(a => a.Method.Contains($"::{name}(", StringComparison.Ordinal));
					// Some code of the class library cannot be followed. Then nobody knows, and the detail still has the difference.
					await Assert.That(answer.Result).IsEqualTo(LogicResult.Different).Or.IsEqualTo(LogicResult.NotComparable).Because($"{name}: {answer.Detail}");
					await Assert.That(answer.Detail).IsNotNull();
				}
			}
		}
		finally
		{
			Directory.Delete(folder, true);
		}
	}

	private static string GetInput(string name)
	{
		string? value = Environment.GetEnvironmentVariable(name);
		Skip.Unless(!string.IsNullOrEmpty(value), Requirements);
		return value!;
	}
}
