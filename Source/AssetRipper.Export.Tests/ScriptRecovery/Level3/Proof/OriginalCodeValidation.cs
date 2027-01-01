using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Comparison;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Concurrent;
using System.Collections.Immutable;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Proof;

/// <summary>
/// Runs the evaluator and the comparison on the IL of real assemblies, where the right answers are known.
/// </summary>
internal class OriginalCodeValidation
{
	private const string Requirements = "Needs assemblies. Set ASSETRIPPER_MONO_MANAGED (the Managed folder of a Mono build).";
	private const int MaximumExamples = 60;

	[Test]
	[Explicit]
	public async Task ABodyIsNeverDifferentFromItself()
	{
		ManagedFolder folder = Load("ASSETRIPPER_MONO_MANAGED");
		BodyComparer[] comparers = [.. Enumerable.Range(0, Environment.ProcessorCount).Select(_ => new BodyComparer(folder.Model, folder.Model))];
		ConcurrentDictionary<BodyComparison, int> results = new();
		ConcurrentDictionary<string, int> reasons = new(StringComparer.Ordinal);
		ConcurrentBag<string> problems = [];
		Run(folder, comparers, (comparer, method, body) =>
		{
			if (comparer.Compare(method, body, body, out string? detail) is not BodyComparison.Identical)
			{
				problems.Add($"not identical: {method}: {detail}");
			}
			BodyComparison result = comparer.CompareMeaning(method, body, body, out detail);
			results.AddOrUpdate(result, 1, (_, count) => count + 1);
			if (result is BodyComparison.Different)
			{
				problems.Add($"different: {method}: {detail}");
			}
			else if (result is BodyComparison.Undecided)
			{
				reasons.AddOrUpdate(Shorten(detail ?? ""), 1, (_, count) => count + 1);
			}
		});

		Report(results, reasons, problems);
		await Assert.That(problems).IsEmpty();
	}

	[Test]
	[Explicit]
	public async Task ABodyWithAChangedConstantIsHardlyEverTheSame()
	{
		ManagedFolder folder = Load("ASSETRIPPER_MONO_MANAGED");
		BodyComparer[] comparers = [.. Enumerable.Range(0, Environment.ProcessorCount).Select(_ => new BodyComparer(folder.Model, folder.Model))];
		ConcurrentDictionary<BodyComparison, int> results = new();
		ConcurrentBag<string> problems = [];
		Run(folder, comparers, (comparer, method, body) =>
		{
			for (int i = 0; i < body.Instructions.Count; i++)
			{
				CilInstruction instruction = body.Instructions[i];
				if (!instruction.IsLdcI4() || body.ExceptionHandlers.Count > 0)
				{
					continue;
				}
				CilMethodBody changed = Copy(body, i, CilInstruction.CreateLdcI4(unchecked(instruction.GetLdcI4Constant() + 1)));
				BodyComparison result = comparer.Compare(method, changed, body, out _);
				results.AddOrUpdate(result, 1, (_, count) => count + 1);
				if (result is BodyComparison.Identical or BodyComparison.Equivalent or BodyComparison.EquivalentOnSomePaths)
				{
					problems.Add($"{result}: {method}: constant {instruction.GetLdcI4Constant()} at {i}");
				}
				break;
			}
		});

		Report(results, new ConcurrentDictionary<string, int>(), problems);
		using (Assert.Multiple())
		{
			await Assert.That(results.GetValueOrDefault(BodyComparison.Identical)).IsEqualTo(0);
			// A few constants really do not matter: they go into a local that nothing reads, or only a branch looks at them.
			await Assert.That(results.GetValueOrDefault(BodyComparison.Equivalent)).IsLessThan(results.GetValueOrDefault(BodyComparison.Different) / 20);
		}
	}

	/// <summary>
	/// Takes the meaning of original code without branches as that of machine code. The checker then has nothing to complain about
	/// except for rules that are too strict for real C# code, and it has to notice every change.
	/// </summary>
	[Test]
	[Explicit]
	public async Task TheCheckerAcceptsOriginalCodeAndNoChange()
	{
		ManagedFolder folder = Load("ASSETRIPPER_MONO_MANAGED");
		MetadataLayout layout = new(folder.Model);
		BodyChecker checker = new(folder.Model, layout, new PermissiveRules(), new PermissiveRules());
		int accepted = 0;
		int changed = 0;
		ConcurrentBag<string> missed = [];
		ConcurrentDictionary<string, int> reasons = new(StringComparer.Ordinal);
		ConcurrentBag<(string Rule, string Method, string Detail)> problems = [];
		Run(folder, new int[Environment.ProcessorCount], (_, method, body) =>
		{
			if (body.ExceptionHandlers.Count > 0 || body.Instructions.Any(i => i.IsBranch() || i.OpCode.Code is CilCode.Switch))
			{
				return;
			}
			try
			{
				CheckResult result = Check(method, body, body);
				if (result.IsAccepted)
				{
					Interlocked.Increment(ref accepted);
					foreach ((string description, CilMethodBody other) in Change(body))
					{
						Interlocked.Increment(ref changed);
						if (Check(method, body, other).IsAccepted)
						{
							missed.Add($"{method}: {description}");
						}
					}
				}
				else if (result.Detail!.EndsWith("has other constructors", StringComparison.Ordinal))
				{
					// This rule is about stubs, and original code has none.
					reasons.AddOrUpdate("field initializers in one of several constructors", 1, (_, count) => count + 1);
				}
				else
				{
					// The first words of the detail tell which rule it was.
					problems.Add(($"{result.Obligation}: {string.Join(' ', result.Detail!.Split(' ').Take(2))}", method.ToString(), result.Detail));
				}
			}
			catch (Exception exception) when (exception is IlEvaluationException or StubException)
			{
				reasons.AddOrUpdate(Shorten(exception.Message), 1, (_, count) => count + 1);
			}
		});

		Console.WriteLine($"accepted {accepted}, rejected {problems.Count}, not evaluated {reasons.Values.Sum()}");
		foreach (IGrouping<string, (string Rule, string Method, string Detail)> group in problems.OrderBy(p => p.Method, StringComparer.Ordinal).GroupBy(p => p.Rule).OrderBy(g => g.Key, StringComparer.Ordinal))
		{
			Console.WriteLine($"{group.Count()} times {group.Key}");
			foreach ((_, string method, string detail) in group.Take(MaximumExamples / 10))
			{
				Console.WriteLine($"  {method}: {detail}");
			}
		}
		Console.WriteLine($"changed {changed}, not noticed {missed.Count}");
		foreach (string change in missed.Order(StringComparer.Ordinal).Take(MaximumExamples))
		{
			Console.WriteLine($"  {change}");
		}
		using (Assert.Multiple())
		{
			await Assert.That(problems.Count).IsLessThan(accepted / 100);
			// The value of an instruction can be thrown away or cut to a part that does not change.
			await Assert.That(missed.Count).IsLessThan(changed / 1000);
		}

		CheckResult Check(ManagedMethod method, CilMethodBody original, CilMethodBody generated)
		{
			TermFactory terms = new(EngineLimits.Default);
			return checker.Check(Lift(folder.Model, layout, terms, method, original), new GeneratedBody(generated, new Witness([new CutPoint(0, 0, [])], [], [])));
		}
	}

	[Test]
	[Explicit]
	public async Task TwoBuildsOfOneSourceAreTheSame()
	{
		ManagedFolder first = Load("ASSETRIPPER_IL2CPP_MANAGED");
		ManagedFolder second = Load("ASSETRIPPER_MONO_MANAGED");
		BodyComparer comparer = new(first.Model, second.Model);
		MemberMap map = new(second.Model);
		ComparisonGate gate = new();
		ConcurrentBag<string> problems = [];
		int missing = 0;
		foreach (ModuleDefinition module in first.Modules.Where(m => m.Assembly!.Name!.Value is "Assembly-CSharp" or "Corpus.Core" or "Cinemachine"))
		{
			foreach (ManagedMethod method in first.GetMethods(module))
			{
				if (map.Find(method)?.Definition.CilMethodBody is { } original)
				{
					gate.Add(method.ToString(), comparer.Compare(method, method.Definition.CilMethodBody!, original, out string? detail), detail);
				}
				else
				{
					missing++;
				}
			}
		}

		Console.WriteLine($"{gate.GetSummary()}, not in the other build {missing}");
		foreach (string problem in gate.FindProblems([]).Take(MaximumExamples))
		{
			Console.WriteLine(problem);
		}
		await Assert.That(gate.FindProblems([]).Where(p => p.StartsWith("different", StringComparison.Ordinal))).IsEmpty();
	}

	/// <summary>
	/// The meaning of IL without branches, in the form in which the lifter gives that of machine code.
	/// </summary>
	private static LiftedMethod Lift(ManagedModel model, MetadataLayout layout, TermFactory terms, ManagedMethod method, CilMethodBody body)
	{
		ImmutableArray<Term> nonNull = EntryFacts.GetNonNull(method, terms);
		ImmutableArray<ManagedType> initialized = EntryFacts.GetInitializedClasses(method);
		EffectRecorder recorder = new(terms, 0, nonNull, initialized);
		ModelMembers members = new(model);
		IlContext context = new(model, members, layout, terms, recorder);
		ImmutableArray<IlSlot> arguments = [.. method.ArgumentTypes.Select((t, i) => new IlSlot(t, context.FromLocation(terms.Argument(i, t), t)))];
		ImmutableArray<ManagedType> types = [.. body.LocalVariables.Select(l => members.GetType(l.VariableType, method))];
		ImmutableArray<IlSlot> locals = [.. types.Select(t => new IlSlot(t, context.FromLocation(context.Memory.GetZero(t), t)))];
		IlState state = new(method, new IlCode(body), 0, arguments, locals);
		IlExit exit = new IlEvaluator(context, new IlPaths(terms, []), new HashSet<int>()).Run(state, new HashSet<int>());
		BlockExit end = exit.Kind is IlExitKind.Throw ? BlockExit.Throw(exit.Value!) : BlockExit.Return(exit.Value);
		return new LiftedMethod(method, terms, [], [new LiftedBlock(0, 0, [], nonNull, initialized, [.. recorder.Effects], end)]);
	}

	private static ManagedFolder Load(string variable)
	{
		string? path = Environment.GetEnvironmentVariable(variable);
		Skip.Unless(!string.IsNullOrEmpty(path), Requirements);
		return new ManagedFolder(path!);
	}

	/// <summary>
	/// Runs an action for every method, with one tool for each thread.
	/// </summary>
	private static void Run<T>(ManagedFolder folder, T[] tools, Action<T, ManagedMethod, CilMethodBody> action)
	{
		string? filter = Environment.GetEnvironmentVariable("ASSETRIPPER_ASSEMBLIES");
		ImmutableArray<ManagedMethod> methods =
		[
			.. folder.Modules
				.Where(m => string.IsNullOrEmpty(filter) || filter.Split(',').Contains(m.Assembly!.Name!.Value))
				.SelectMany(folder.GetMethods),
		];
		// The metadata is loaded on first use, which is not safe from several threads.
		foreach (ManagedMethod method in methods)
		{
			_ = method.Definition.CilMethodBody!.Instructions.Count;
		}
		Parallel.For(0, tools.Length, worker =>
		{
			for (int i = worker; i < methods.Length; i += tools.Length)
			{
				action(tools[worker], methods[i], methods[i].Definition.CilMethodBody!);
			}
		});
	}

	private static void Report(ConcurrentDictionary<BodyComparison, int> results, ConcurrentDictionary<string, int> reasons, ConcurrentBag<string> problems)
	{
		Console.WriteLine(string.Join(", ", results.OrderBy(r => r.Key).Select(r => $"{r.Key} {r.Value}")));
		foreach ((string reason, int count) in reasons.OrderByDescending(r => r.Value).ThenBy(r => r.Key, StringComparer.Ordinal).Take(MaximumExamples))
		{
			Console.WriteLine($"  {count,6}  {reason}");
		}
		foreach (string problem in problems.Order(StringComparer.Ordinal).Take(MaximumExamples))
		{
			Console.WriteLine(problem);
		}
	}

	/// <summary>
	/// Leaves out the names in a reason, so that the same reason in different methods counts as one.
	/// </summary>
	private static string Shorten(string detail)
	{
		int end = detail.IndexOf(": ", StringComparison.Ordinal);
		return end < 0 ? detail : detail[..end];
	}

	/// <summary>
	/// Copies of a body, each with one other constant, string or field.
	/// </summary>
	private static IEnumerable<(string Description, CilMethodBody Body)> Change(CilMethodBody body)
	{
		for (int i = 0; i < body.Instructions.Count; i++)
		{
			CilInstruction instruction = body.Instructions[i];
			CilInstruction? replacement = instruction.Operand switch
			{
				_ when instruction.IsLdcI4() => CilInstruction.CreateLdcI4(instruction.GetLdcI4Constant() ^ 1),
				string text => new CilInstruction(instruction.OpCode, text + " "),
				float number => new CilInstruction(instruction.OpCode, -number),
				FieldDefinition { DeclaringType: { } type } field when type.Fields.FirstOrDefault(f => f != field && f.IsStatic == field.IsStatic && !f.IsLiteral && f.Signature?.FieldType.FullName == field.Signature?.FieldType.FullName) is { } other
					=> new CilInstruction(instruction.OpCode, other),
				_ => null,
			};
			if (replacement is not null)
			{
				yield return ($"{instruction} -> {replacement}", Copy(body, i, replacement));
			}
		}
	}

	/// <summary>
	/// A copy of a body with one other instruction.
	/// </summary>
	private static CilMethodBody Copy(CilMethodBody body, int index, CilInstruction replacement)
	{
		IlCode code = new(body);
		List<CilInstruction> instructions = [];
		for (int i = 0; i < code.Instructions.Length; i++)
		{
			CilInstruction instruction = i == index ? replacement : code.Instructions[i];
			instructions.Add(code.GetTargets(i) switch
			{
				{ IsEmpty: true } => instruction,
				[int target] when instruction.OpCode.Code is not CilCode.Switch => new CilInstruction(instruction.OpCode, target),
				ImmutableArray<int> targets => new CilInstruction(instruction.OpCode, targets.ToArray()),
			});
		}
		CilMethodBody result = ProofSample.CreateBody(instructions, []);
		foreach (CilLocalVariable local in body.LocalVariables)
		{
			result.LocalVariables.Add(new CilLocalVariable(local.VariableType));
		}
		result.InitializeLocals = body.InitializeLocals;
		return result;
	}

	/// <summary>
	/// Rules that allow everything and know no empty method.
	/// </summary>
	private sealed class PermissiveRules : IAccessRules, ICalleeSummaries
	{
		public bool CanAccess(ManagedMethod from, ManagedType type)
		{
			return true;
		}

		public bool CanAccess(ManagedMethod from, ManagedField field, ManagedType? receiver)
		{
			return true;
		}

		public bool CanAccess(ManagedMethod from, ManagedMethod method, ManagedType? receiver)
		{
			return true;
		}

		public bool IsCompilerGenerated(ManagedMethod from, ManagedField field)
		{
			return false;
		}

		public bool IsLambda(ManagedMethod from, ManagedMethod method)
		{
			return true;
		}

		public bool IsCompilerGenerated(ManagedMethod from, ManagedMethod method)
		{
			return false;
		}

		public bool IsEmpty(ManagedMethod method)
		{
			return false;
		}

		public CalleeMeaning? FindMeaning(ManagedMethod method)
		{
			return null;
		}
	}
}
