using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Proof;

/// <summary>
/// Compares a recovered body with the original one, first instruction by instruction, then as terms, then in many concrete states.
/// </summary>
/// <remarks>
/// <para>
/// "Equivalent" needs a proof for every path. "Different" needs a state in which the two bodies do different things that another
/// method can see, or a called method that the original does not call. Whatever is in between is "undecided": usually a rule is
/// missing.
/// </para>
/// <para>
/// A loop has endlessly many paths. Then all those with a few rounds are compared, together with what both bodies have done by then on
/// the longer ones, and the concrete states run it to its end. If there are still too many, some of them have to be enough. The result
/// says that this is not a proof.
/// </para>
/// <para>
/// A method that only the original body calls was probably put into its caller by the native compiler. Then its original code takes
/// the place of the call, and the detail names it. If that does not explain a difference, all calls in both bodies are replaced.
/// </para>
/// </remarks>
internal sealed class BodyComparer : IBodyComparer
{
	private const int StateCount = 60;
	private const int MaximumDepth = 4;
	private const int MaximumPathCount = 300;
	private const int MaximumPathCountWithHandlers = 2000;
	private const int SampledPathCount = 100;
	private const int MaximumUnfinishedStates = 6;
	private const string SameCode = ", but both certainly do the same if the code of each method takes the place of its calls";
	private static readonly ImmutableArray<int> Rounds = [16, 8, 4, 2];
	private readonly ManagedModel recovered;
	private readonly ManagedModel original;
	private readonly MatchedMembers members;
	private readonly MemberMap map;
	private readonly ITypeLayout layout;
	private readonly EngineLimits symbolicLimits = EngineLimits.Default with { TermWork = 400000 };
	private readonly EngineLimits concreteLimits = EngineLimits.Default with { TermWork = 5000 };

	/// <param name="recovered">The build with the recovered bodies.</param>
	/// <param name="original">The build with the original bodies.</param>
	public BodyComparer(ManagedModel recovered, ManagedModel original)
	{
		this.recovered = recovered;
		this.original = original;
		map = new MemberMap(original);
		members = new MatchedMembers(recovered, original, map);
		layout = new MetadataLayout(original);
	}

	public BodyComparison Compare(ManagedMethod method, CilMethodBody recovered, CilMethodBody original, out string? detail)
	{
		return Compare(method, recovered, original, true, out detail);
	}

	/// <summary>
	/// Compares only what two original bodies do, even if they have the same instructions.
	/// </summary>
	/// <remarks>
	/// A body that is compared with itself in this way shows whether the evaluator gives the same answer twice.
	/// </remarks>
	public BodyComparison CompareMeaning(ManagedMethod method, CilMethodBody first, CilMethodBody second, out string? detail)
	{
		return Compare(method, first, second, false, out detail);
	}

	/// <summary>
	/// Whether the only difference between two bodies is that they name other methods with the same meaning, such as <c>!(a == b)</c> and
	/// <c>a != b</c>. In the scripts of a game that is a mistake, because the source gets the wrong name.
	/// </summary>
	/// <param name="result">The result of a comparison.</param>
	/// <param name="detail">Its detail.</param>
	public static bool IsSameWithOtherNames(BodyComparison result, string? detail)
	{
		return result is BodyComparison.Different && detail is not null && detail.EndsWith(SameCode, StringComparison.Ordinal);
	}

	private BodyComparison Compare(ManagedMethod method, CilMethodBody recovered, CilMethodBody original, bool isRecovered, out string? detail)
	{
		try
		{
			ManagedMethod counterpart = this.recovered == this.original ? method : map.Find(method) ?? throw new StubException(StubReason.UnresolvedMetadata, $"{method} is not in the original build");
			counterpart = members.GetInstance(counterpart);
			Side a = new(recovered, !isRecovered, [.. recovered.LocalVariables.Select(l => this.recovered == this.original ? members.GetType(l.VariableType, counterpart) : members.GetRecoveredType(l.VariableType, counterpart))]);
			Side b = new(original, true, [.. original.LocalVariables.Select(l => members.GetType(l.VariableType, counterpart))]);
			if (isRecovered && IlInstructionComparer.FindDifference(members, counterpart, (a.Body, a.Locals), (b.Body, b.Locals)) is null)
			{
				detail = null;
				return BodyComparison.Identical;
			}
			return Compare(counterpart, a, b, out detail);
		}
		catch (Exception exception) when (exception is IlEvaluationException or StubException)
		{
			detail = exception.Message;
			return BodyComparison.Undecided;
		}
	}

	private BodyComparison Compare(ManagedMethod method, Side recovered, Side original, out string? detail)
	{
		HashSet<ManagedMethod> callees = FindCallees(method, recovered.Body, 0);
		Verdict verdict = Compare(method, recovered, original, _ => false, m => !callees.Contains(m));
		string? contradiction = verdict.IsProof ? null : FindContradiction(method, recovered, original, _ => false, m => !callees.Contains(m));
		if (contradiction is null)
		{
			if (verdict.Difference is not null && AreEqualWithoutCalls(method, recovered, original, callees))
			{
				detail = null;
				return BodyComparison.Equivalent;
			}
			detail = verdict.Difference ?? verdict.Describe();
			return verdict.Result;
		}
		// The compiler may have put only some calls of a method into the caller.
		verdict = Compare(method, recovered, original, _ => true, _ => true);
		if (!verdict.IsProof && FindContradiction(method, recovered, original, _ => true, _ => true) is { } remaining)
		{
			detail = remaining;
			return FindClosedCall(method, original, remaining) is null ? BodyComparison.Different : BodyComparison.Undecided;
		}
		HashSet<ManagedMethod> known = FindCallees(method, original.Body, MaximumDepth);
		if (callees.FirstOrDefault(c => !known.Contains(c)) is { } unknown)
		{
			detail = $"the original does not call {unknown}{(verdict.IsProof ? SameCode : "")}";
			return BodyComparison.Different;
		}
		detail = verdict.Difference ?? verdict.Describe();
		return verdict.Result;
	}

	/// <summary>
	/// The method behind a difference if the original only calls something whose code cannot take the place of the call, because it has an
	/// exception handler. The native compiler can have done that. For example, the original <c>MoveNext</c> of an iterator with a
	/// <c>finally</c> calls <c>Dispose</c>, which looks at the state first and then often does nothing.
	/// </summary>
	private ManagedMethod? FindClosedCall(ManagedMethod method, Side original, string difference)
	{
		return FindCallees(method, original.Body, 0).FirstOrDefault(c => c.Definition.CilMethodBody is { ExceptionHandlers.Count: > 0 }
			&& difference.Contains($"instead of \"Call {c}: ", StringComparison.Ordinal));
	}

	/// <summary>
	/// Whether both bodies do the same if every call is replaced by the code of its method. The compiler may have moved a store to the
	/// other side of a call that has nothing to do with it.
	/// </summary>
	private bool AreEqualWithoutCalls(ManagedMethod method, Side recovered, Side original, HashSet<ManagedMethod> callees)
	{
		if (!callees.IsSubsetOf(FindCallees(method, original.Body, MaximumDepth)))
		{
			return false;
		}
		try
		{
			return Compare(method, recovered, original, _ => true, _ => true).IsProof;
		}
		catch (Exception exception) when (exception is IlEvaluationException or StubException)
		{
			// One of the methods cannot be evaluated.
			return false;
		}
	}

	/// <summary>
	/// Compares the terms. If the loops have too many paths, fewer rounds have to be enough.
	/// </summary>
	private Verdict Compare(ManagedMethod method, Side recovered, Side original, Func<ManagedMethod, bool> isExpandedInRecovered, Func<ManagedMethod, bool> isExpandedInOriginal)
	{
		string? limit = null;
		foreach ((int rounds, bool areAll) in Rounds.Select(r => (r, true)).Append((Rounds[0], false)))
		{
			try
			{
				TermFactory terms = new(symbolicLimits);
				IPaths paths = areAll ? new AllPaths(terms, HasHandlers(recovered, original) ? MaximumPathCountWithHandlers : MaximumPathCount) : new SampledPaths(terms, SampledPathCount);
				return Compare(method, recovered, original, isExpandedInRecovered, isExpandedInOriginal, terms, paths, rounds);
			}
			catch (StubException exception) when (exception.Reason is StubReason.WorkLimit or StubReason.TermLimit or StubReason.TermDepthLimit)
			{
				limit = exception.Message;
			}
		}
		return new Verdict(limit, "", null);
	}

	/// <summary>
	/// Goes through all pairs of paths until the terms show a difference.
	/// </summary>
	private Verdict Compare(ManagedMethod method, Side recovered, Side original, Func<ManagedMethod, bool> isExpandedInRecovered, Func<ManagedMethod, bool> isExpandedInOriginal, TermFactory terms, IPaths paths, int rounds)
	{
		// One of two loops that do the same can come to its start more often, for example because it is tested at the end.
		int moreRounds = 2 * rounds + 4;
		SortedSet<string> names = new(StringComparer.Ordinal);
		string? difference = null;
		bool isUnfinished = false;
		bool hasHandlers = HasHandlers(recovered, original);
		while (difference is null && paths.MoveNext())
		{
			BodyRun a = Start(terms, method, recovered, isExpandedInRecovered, _ => paths);
			Continue(a, rounds);
			BodyRun b = Start(terms, method, original, isExpandedInOriginal, _ => paths);
			Continue(b, a.Exit is null ? rounds : moreRounds);
			if (b.Exit is not null)
			{
				Continue(a, moreRounds);
			}
			names.UnionWith(b.Expansion.Expanded.Select(m => m.ToString()));
			bool isPathUnfinished = a.Exit is null && b.Exit is null;
			isUnfinished |= isPathUnfinished;
			(List<Effect> effectsA, Term? valueA) = HiddenVariables.Normalize(terms, a.Effects, a.Exit?.Value);
			(List<Effect> effectsB, Term? valueB) = HiddenVariables.Normalize(terms, b.Effects, b.Exit?.Value);
			difference = TraceComparer.FindDifference(terms, paths.Conditions, effectsA, effectsB, isPathUnfinished)
				?? FindDifference(paths.Conditions, a.Exit, valueA, b.Exit, valueB);
		}
		string? limit = !paths.AreAll ? $"{SampledPathCount} paths" : isUnfinished ? $"{rounds} rounds" : null;
		return new Verdict(difference, string.Join(", ", names), limit);

		void Continue(BodyRun run, int maximumRounds)
		{
			if (hasHandlers)
			{
				// Every effect can throw, and both bodies do it at the same one.
				run.Continue(maximumRounds, (_, number) => paths.Decide(terms.Symbol(int.MaxValue, number, 1, null)));
			}
			else
			{
				run.Continue(maximumRounds);
			}
		}
	}

	/// <summary>
	/// Whether it matters where an exception is thrown.
	/// </summary>
	private static bool HasHandlers(Side recovered, Side original)
	{
		return recovered.Body.ExceptionHandlers.Count > 0 || original.Body.ExceptionHandlers.Count > 0;
	}

	private static string? FindDifference(PathConditions conditions, IlExit? a, Term? valueA, IlExit? b, Term? valueB)
	{
		if (a is null || b is null)
		{
			return a == b ? null : $"{(a is null ? "the recovered body" : "the original")} makes more rounds than the other one";
		}
		valueA = valueA is null ? null : conditions.Apply(valueA);
		valueB = valueB is null ? null : conditions.Apply(valueB);
		return a.Kind != b.Kind || valueA != valueB
			? $"{a.Kind} {valueA?.ToString() ?? "nothing"} instead of {b.Kind} {valueB?.ToString() ?? "nothing"}"
			: null;
	}

	/// <summary>
	/// Runs both bodies in the same states and describes the first one that they leave differently, or returns null.
	/// </summary>
	private string? FindContradiction(ManagedMethod method, Side recovered, Side original, Func<ManagedMethod, bool> isExpandedInRecovered, Func<ManagedMethod, bool> isExpandedInOriginal)
	{
		ImmutableArray<UInt128> constants = [.. FindConstants(recovered.Body).Concat(FindConstants(original.Body)).Distinct().Order()];
		int unfinished = 0;
		bool hasHandlers = HasHandlers(recovered, original);
		for (int seed = 0; seed < StateCount && unfinished < MaximumUnfinishedStates; seed++)
		{
			int state = seed;
			if (RunIn(state, recovered, isExpandedInRecovered) is not var (a, isEndA) || RunIn(state, original, isExpandedInOriginal) is not var (b, isEndB))
			{
				continue;
			}
			if (!isEndA && !isEndB)
			{
				unfinished++;
			}
			int count = int.Min(a.Count, b.Count);
			int index = Enumerable.Range(0, count).FirstOrDefault(i => a[i] != b[i], count);
			// A body that takes too long could still do what the other one has done.
			bool isDifferent = index < count || (isEndA && a.Count < b.Count) || (isEndB && b.Count < a.Count);
			if (isDifferent && !IsExplained(a, b))
			{
				return $"in state {state}: \"{a.ElementAtOrDefault(index) ?? "nothing"}\" instead of \"{b.ElementAtOrDefault(index) ?? "nothing"}\"";
			}
		}
		return null;

		// The trace and whether the body has ended, or null if the state says nothing because a local matters whose address is known elsewhere.
		(List<string> Trace, bool IsEnd)? RunIn(int state, Side side, Func<ManagedMethod, bool> isExpanded)
		{
			List<ConcreteValues> values = [];
			BodyRun run = Start(new TermFactory(concreteLimits), method, side, isExpanded, recorder =>
			{
				values.Add(new ConcreteValues(this.original, layout, recorder, constants, state));
				return values[^1];
			});
			try
			{
				if (hasHandlers)
				{
					int calls = 0;
					run.Continue(int.MaxValue, (effect, _) => effect.Kind switch
					{
						EffectKind.NullCheck => values[^1].Evaluate(effect.Arguments[0]) == UInt128.Zero,
						EffectKind.ThrowIf => values[^1].Evaluate(effect.Arguments[0]) != UInt128.Zero,
						EffectKind.Call or EffectKind.VirtualCall => values[^1].DoesThrow(calls++),
						_ => false,
					});
				}
				else
				{
					run.Continue(int.MaxValue);
				}
			}
			catch (StubException exception) when (exception.Reason is StubReason.WorkLimit or StubReason.TermLimit or StubReason.TermDepthLimit)
			{
				// A loop takes too long. What the body has done until then counts.
			}
			List<string> trace = ConcreteTrace.Create(values[^1], method, run.Effects, run.Exit, run.Thrown);
			return values.Any(v => v.UsesVariables) ? null : (trace, run.Exit is not null);
		}
	}

	/// <summary>
	/// Whether two traces differ only because the runtime has its own code for a method of the class library, so that the recovered
	/// body does not call it.
	/// </summary>
	private static bool IsExplained(List<string> recovered, List<string> original)
	{
		for (int i = 0; i < original.Count; i++)
		{
			string expected = original[i];
			string actual = recovered.ElementAtOrDefault(i) ?? "";
			if (expected != actual)
			{
				bool isReplaceable = expected.StartsWith("Call System.", StringComparison.Ordinal) || expected.StartsWith("Call UnityEngine.Mathf", StringComparison.Ordinal);
				return isReplaceable && !actual.StartsWith(expected[..expected.IndexOf(": ", StringComparison.Ordinal)], StringComparison.Ordinal);
			}
		}
		return false;
	}

	/// <summary>
	/// The methods that a body names in calls, and those that their original code names, down to a certain depth.
	/// </summary>
	private HashSet<ManagedMethod> FindCallees(ManagedMethod method, CilMethodBody body, int depth)
	{
		HashSet<ManagedMethod> result = [];
		List<(ManagedMethod Method, CilMethodBody Body)> current = [(method, body)];
		for (int i = 0; i <= depth && current.Count > 0; i++)
		{
			List<(ManagedMethod, CilMethodBody)> next = [];
			foreach ((ManagedMethod caller, CilMethodBody callerBody) in current)
			{
				CilInstruction? previous = null;
				foreach (CilInstruction instruction in callerBody.Instructions)
				{
					if (instruction.OpCode.Code is CilCode.Call or CilCode.Callvirt or CilCode.Newobj && FindMethod(instruction, caller) is { } callee)
					{
						Add(callee);
						if (instruction.OpCode.Code is CilCode.Callvirt && FindReached(callee, previous, caller) is { } reached)
						{
							Add(reached);
						}
					}
					previous = instruction;
				}

				void Add(ManagedMethod found)
				{
					if (result.Add(found) && found.Definition.CilMethodBody is { } body)
					{
						next.Add((found, body));
					}
				}
			}
			current = next;
		}
		return result;
	}

	/// <summary>
	/// The method that a virtual call reaches if the instruction before it says which value the object is made from, or null.
	/// </summary>
	private ManagedMethod? FindReached(ManagedMethod named, CilInstruction? previous, ManagedMethod caller)
	{
		if (previous is not { OpCode.Code: CilCode.Box or CilCode.Constrained, Operand: ITypeDefOrRef type })
		{
			return null;
		}
		try
		{
			return VirtualMethods.FindImplementation(original, named, members.GetType(type, caller));
		}
		catch (StubException)
		{
			// The type is from an assembly that is missing.
			return null;
		}
	}

	private ManagedMethod? FindMethod(CilInstruction instruction, ManagedMethod caller)
	{
		try
		{
			return members.GetMethod((IMethodDescriptor)instruction.Operand!, caller);
		}
		catch (StubException)
		{
			// The operand is a method of an array type or of an assembly that is missing. The evaluator stops there too.
			return null;
		}
	}

	private BodyRun Start(TermFactory terms, ManagedMethod method, Side side, Func<ManagedMethod, bool> isExpanded, Func<EffectRecorder, IIlDecisions> createDecisions)
	{
		CallExpansion expansion = new(CreateContext([]), isExpanded, method);
		return new BodyRun(expansion, CreatePart,
			() => expansion.CreateState(method, side.Body, side.Locals, [.. method.ArgumentTypes.Select((t, i) => terms.Argument(i, t))], side.IsOriginal));

		IlContext CreateContext(IReadOnlyList<Term> exceptions)
		{
			EffectRecorder recorder = new(terms, 0, EntryFacts.GetNonNull(method, terms).Concat(exceptions), EntryFacts.GetInitializedClasses(method));
			return new IlContext(original, members, layout, terms, recorder, true);
		}

		BodyRunPart CreatePart(CallExpansion expansion, IReadOnlyList<Term> exceptions)
		{
			IlContext context = CreateContext(exceptions);
			expansion.Context = context;
			return new BodyRunPart(terms, original, context.Recorder, new IlEvaluator(context, createDecisions(context.Recorder), new HashSet<int>(), expansion));
		}
	}

	private static IEnumerable<UInt128> FindConstants(CilMethodBody body)
	{
		foreach (CilInstruction instruction in body.Instructions)
		{
			long? value = instruction.IsLdcI4() ? instruction.GetLdcI4Constant() : instruction.Operand as long?;
			if (value is not null)
			{
				yield return unchecked((ulong)value.Value);
				yield return unchecked((ulong)value.Value + 1);
			}
		}
	}

	private sealed record Side(CilMethodBody Body, bool IsOriginal, ImmutableArray<ManagedType> Locals);

	/// <summary>
	/// What the terms say.
	/// </summary>
	/// <param name="Difference">The first difference, or null if there is none.</param>
	/// <param name="Expanded">The names of the methods whose code took the place of a call in the original.</param>
	/// <param name="Limit">What was looked at, or null if every path came to its end.</param>
	private sealed record Verdict(string? Difference, string Expanded, string? Limit)
	{
		public bool IsProof => Difference is null && Limit is null;

		public BodyComparison Result => Difference is not null ? BodyComparison.Undecided
			: Limit is null ? BodyComparison.Equivalent
			: BodyComparison.EquivalentOnSomePaths;

		public string? Describe()
		{
			string[] parts = [.. Expanded.Length == 0 ? Array.Empty<string>() : [$"expanded: {Expanded}"], .. Limit is null ? Array.Empty<string>() : [$"only {Limit}"]];
			return parts.Length == 0 ? null : string.Join("; ", parts);
		}
	}
}
