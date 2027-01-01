using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Comparison;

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
/// <para>
/// The body of a method that nobody could recover returns zero, and that is not what the method does. Two such methods are not the same.
/// So the caller says which code is known, and only that takes the place of a call. The same goes for methods of the class library that only
/// have a body because every method needs one, see <see cref="StandInBodies"/>.
/// </para>
/// </remarks>
internal sealed class BodyComparer : IBodyComparer
{
	private const int MaximumDepth = 4;
	private const int MaximumWorkForStates = 10;
	private const int MaximumUnfinishedStates = 6;
	private const string SameCode = ", but both certainly do the same if the code of each method takes the place of its calls";

	/// <summary>
	/// Stands between a difference that was seen and the reason why the code behind a call could not be followed.
	/// </summary>
	private const string UnfollowedCall = ", but the code of a call cannot be followed: ";
	private static readonly ImmutableArray<int> Rounds = [16, 8, 4, 2];
	private readonly ManagedModel recovered;
	private readonly ManagedModel original;
	private readonly MatchedMembers members;
	private readonly MemberMap map;
	private readonly ITypeLayout layout;
	private readonly Func<MethodDefinition, bool> hasKnownCode;
	private readonly EngineLimits concreteLimits = EngineLimits.Default with { TermWork = 5000 };
	private readonly bool isRecompiled;
	private readonly HashSet<MethodDefinition> usedCode = [];
	private ComparisonBudget budget = ComparisonBudget.Full;
	private StateMachineComparison? stateMachine;
	private long work;

	/// <summary>
	/// Finds the members of both builds.
	/// </summary>
	public MatchedMembers Members => members;

	/// <summary>
	/// The methods of the second build whose code the last answer depends on, apart from the body itself.
	/// </summary>
	public IReadOnlyCollection<MethodDefinition> UsedCode => usedCode;

	/// <param name="recovered">The build with the recovered bodies.</param>
	/// <param name="original">The build with the original bodies.</param>
	/// <param name="map">Finds the members of the first build in the second one, or null if they have the same names.</param>
	/// <param name="hasKnownCode">Whether the body of a method of the second build is what the method really does, or null if all are.</param>
	/// <param name="isRecompiled">Whether the second build was compiled from the decompiled source of the first one. Then what counts is what the
	/// source says, and not how a compiler does it, see <see cref="KnownCalls"/>, <see cref="HiddenObjects"/>, <see cref="DelegateCaches"/> and
	/// <see cref="StateMachineComparison"/>.</param>
	public BodyComparer(ManagedModel recovered, ManagedModel original, MemberMap? map = null, Func<MethodDefinition, bool>? hasKnownCode = null, bool isRecompiled = false)
	{
		this.isRecompiled = isRecompiled;
		this.recovered = recovered;
		this.original = original;
		this.map = map ??= new MemberMap(original);
		this.hasKnownCode = m => (hasKnownCode is null || hasKnownCode.Invoke(m)) && !StandInBodies.IsStandIn(m, isRecompiled);
		members = new MatchedMembers(recovered, original, map);
		layout = new MetadataLayout(original);
	}

	public BodyComparison Compare(ManagedMethod method, CilMethodBody recovered, CilMethodBody original, out string? detail)
	{
		return Compare(method, recovered, original, ComparisonBudget.Full, out detail);
	}

	/// <summary>
	/// Compares two bodies with a limited amount of work.
	/// </summary>
	/// <param name="method">The method.</param>
	/// <param name="recovered">The recovered body.</param>
	/// <param name="original">The original body.</param>
	/// <param name="budget">The amount of work.</param>
	/// <param name="detail">What is different, or what the answer does not cover.</param>
	public BodyComparison Compare(ManagedMethod method, CilMethodBody recovered, CilMethodBody original, ComparisonBudget budget, out string? detail)
	{
		this.budget = budget;
		usedCode.Clear();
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
		budget = ComparisonBudget.Full;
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

	/// <summary>
	/// Whether a comparison that decided nothing has still seen a difference: the two bodies differ as long as calls stay calls, and the code
	/// behind one of the calls could not be followed.
	/// </summary>
	/// <param name="detail">The detail of the comparison.</param>
	public static bool HasSeenDifference(string? detail)
	{
		return detail is not null && detail.Contains(UnfollowedCall, StringComparison.Ordinal);
	}

	private BodyComparison Compare(ManagedMethod method, CilMethodBody recovered, CilMethodBody original, bool isRecovered, out string? detail)
	{
		try
		{
			ManagedMethod counterpart = this.recovered == this.original ? method : map.Find(method) ?? throw new StubException(StubReason.UnresolvedMetadata, $"{method} is not in the original build");
			counterpart = members.GetInstance(counterpart);
			(ComparedBody a, ComparedBody b) = CreateBodies(counterpart, recovered, original, isRecovered);
			if (isRecovered && HaveSameInstructions(counterpart, a, b))
			{
				detail = null;
				return BodyComparison.Identical;
			}
			return isRecompiled && StateMachineFields.Find(this.original, counterpart, members, recovered, original) is { } fields
				? CompareStateMachines(method, counterpart, a, b, fields, out detail)
				: Compare(counterpart, a, b, out detail);
		}
		catch (Exception exception) when (exception is IlEvaluationException or StubException)
		{
			detail = exception.Message;
			return BodyComparison.Undecided;
		}
	}

	private (ComparedBody Recovered, ComparedBody Original) CreateBodies(ManagedMethod method, CilMethodBody recovered, CilMethodBody original, bool isRecovered)
	{
		ImmutableArray<ManagedField> zero = isRecompiled ? FindZeroFields(method, recovered, original) : [];
		ComparedBody a = new(recovered, isRecompiled || !isRecovered, [.. recovered.LocalVariables.Select(l => this.recovered == this.original ? members.GetType(l.VariableType, method) : members.GetRecoveredType(l.VariableType, method))], zero);
		ComparedBody b = new(original, true, [.. original.LocalVariables.Select(l => members.GetType(l.VariableType, method))], zero);
		return (a, b);
	}

	private bool HaveSameInstructions(ManagedMethod method, ComparedBody recovered, ComparedBody original)
	{
		try
		{
			return IlInstructionComparer.FindDifference(members, method, (recovered.Body, recovered.Locals), (original.Body, original.Locals)) is null;
		}
		catch (StubException) when (isRecompiled)
		{
			// Only one of the bodies names a member that is missing, or the evaluator does not come there.
			return false;
		}
	}

	/// <summary>
	/// The fields to which one of two versions of a constructor stores something. Before that, they are zero. So a compiler can leave out the
	/// store of a zero that the source has, and the other one has it.
	/// </summary>
	private ImmutableArray<ManagedField> FindZeroFields(ManagedMethod method, params ReadOnlySpan<CilMethodBody> bodies)
	{
		if (!method.Definition.IsConstructor || (!method.IsStatic && method.Owner.Kind is not ManagedTypeKind.Reference))
		{
			return [];
		}
		List<ManagedField> result = [];
		foreach (CilMethodBody body in bodies)
		{
			foreach (CilInstruction instruction in body.Instructions)
			{
				if (instruction is { OpCode.Code: CilCode.Stfld or CilCode.Stsfld or CilCode.Ldflda or CilCode.Ldsflda, Operand: IFieldDescriptor operand } && operand.DeclaringType?.Name == method.Owner.Definition!.Name)
				{
					try
					{
						ManagedField field = members.GetField(operand, method);
						if (field.Owner == method.Owner && field.IsStatic == method.IsStatic && !result.Contains(field) && (field.Type.Kind is not ManagedTypeKind.Struct || layout.GetLeaves(field.Type) is not null))
						{
							result.Add(field);
						}
					}
					catch (StubException)
					{
						// The evaluator says it if the field matters.
					}
				}
			}
		}
		return [.. result.OrderBy(f => f.Owner.Definition!.Fields.IndexOf(f.Definition))];
	}

	/// <summary>
	/// Compares iterators and async methods, which have more than one start.
	/// </summary>
	private BodyComparison CompareStateMachines(ManagedMethod method, ManagedMethod counterpart, ComparedBody recovered, ComparedBody original, StateMachineFields fields, out string? detail)
	{
		const string Runner = "MoveNext";
		if (counterpart.Name == Runner)
		{
			return CompareStates(counterpart, recovered, original, fields, out detail).Result;
		}
		// The other methods look at the state too, so the numbers have to be known.
		if (counterpart.Definition.IsConstructor || !recovered.Body.Instructions.Any(i => i.Operand is IFieldDescriptor { Name.Value: "<>1__state" })
			|| method.Owner.Definition!.Methods.FirstOrDefault(m => m.Name == Runner)?.CilMethodBody is not { } runner
			|| counterpart.Owner.Definition!.Methods.FirstOrDefault(m => m.Name == Runner) is not { CilMethodBody: { } otherRunner } definition)
		{
			return Compare(counterpart, recovered, original, out detail);
		}
		usedCode.Add(definition);
		ManagedMethod run = this.original.GetManagedMethod(counterpart.Owner, definition, []);
		(ComparedBody a, ComparedBody b) = CreateBodies(run, runner, otherRunner, true);
		StateMachineFields runFields = StateMachineFields.Find(this.original, run, members, runner, otherRunner)!;
		(BodyComparison result, StateMachineComparison states) = CompareStates(run, a, b, runFields, out detail);
		if (result is BodyComparison.Different or BodyComparison.Undecided)
		{
			detail = $"the states are not known: {detail}";
			return BodyComparison.Undecided;
		}
		string? limit = null;
		foreach ((int, int) pair in states.Pairs.ToArray())
		{
			result = states.CompareAt(pair, (x, y, out d) => Compare(counterpart, recovered with { Entry = x with { Fields = fields } }, original with { Entry = y with { Fields = fields } }, out d), out detail);
			if (result is BodyComparison.Different or BodyComparison.Undecided)
			{
				return result;
			}
			limit ??= result is BodyComparison.EquivalentOnSomePaths ? detail : null;
		}
		detail = limit;
		return limit is null ? BodyComparison.Equivalent : BodyComparison.EquivalentOnSomePaths;
	}

	private (BodyComparison Result, StateMachineComparison States) CompareStates(ManagedMethod method, ComparedBody recovered, ComparedBody original, StateMachineFields fields, out string? detail)
	{
		work = 0;
		stateMachine = new StateMachineComparison(members, fields, (a, b, out d) => Compare(method, recovered with { Entry = a }, original with { Entry = b }, out d), () => work > (long)MaximumWorkForStates * budget.Work);
		try
		{
			return (stateMachine.Compare(out detail), stateMachine);
		}
		finally
		{
			stateMachine = null;
		}
	}

	private BodyComparison Compare(ManagedMethod method, ComparedBody recovered, ComparedBody original, out string? detail)
	{
		HashSet<ManagedMethod> callees = FindCallees(method, recovered.Body, 0);
		if (isRecompiled && !FindCallees(method, original.Body, 0).IsSubsetOf(callees) && AreEqualWithAllCalls(method, recovered, original))
		{
			detail = null;
			return BodyComparison.Equivalent;
		}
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
		try
		{
			verdict = Compare(method, recovered, original, _ => true, _ => true);
		}
		catch (Exception exception) when (isRecompiled && exception is IlEvaluationException or StubException)
		{
			// The two look different as long as the calls stay calls, and nobody knows more. Whoever reads the report should know that.
			detail = $"{contradiction}{UnfollowedCall}{exception.Message}";
			return BodyComparison.Undecided;
		}
		if (!verdict.IsProof && FindContradiction(method, recovered, original, _ => true, _ => true) is { } remaining)
		{
			detail = remaining;
			return FindClosedCall(method, original, remaining) is null ? BodyComparison.Different : BodyComparison.Undecided;
		}
		// If the source was compiled again, the compiler chooses the methods for much of it, such as a comparison with a Nullable. Whoever asks
		// looks at the names if this proves nothing.
		HashSet<ManagedMethod> known = isRecompiled ? callees : FindCallees(method, original.Body, MaximumDepth);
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
	private ManagedMethod? FindClosedCall(ManagedMethod method, ComparedBody original, string difference)
	{
		return FindCallees(method, original.Body, 0).FirstOrDefault(c => FindCode(c) is { ExceptionHandlers.Count: > 0 }
			&& difference.Contains($"instead of \"Call {c}: ", StringComparison.Ordinal));
	}

	/// <summary>
	/// Whether both bodies do the same if every call stays a call. Two compilers can name different methods and mean the same one, and the
	/// code of a method is not always something that can be evaluated.
	/// </summary>
	private bool AreEqualWithAllCalls(ManagedMethod method, ComparedBody recovered, ComparedBody original)
	{
		try
		{
			return Compare(method, recovered, original, _ => false, _ => false).IsProof;
		}
		catch (Exception exception) when (exception is IlEvaluationException or StubException)
		{
			return false;
		}
	}

	/// <summary>
	/// Whether both bodies do the same if every call is replaced by the code of its method. The compiler may have moved a store to the
	/// other side of a call that has nothing to do with it.
	/// </summary>
	private bool AreEqualWithoutCalls(ManagedMethod method, ComparedBody recovered, ComparedBody original, HashSet<ManagedMethod> callees)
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
	private Verdict Compare(ManagedMethod method, ComparedBody recovered, ComparedBody original, Func<ManagedMethod, bool> isExpandedInRecovered, Func<ManagedMethod, bool> isExpandedInOriginal)
	{
		string? limit = null;
		foreach ((int rounds, bool areAll) in Rounds.Select(r => (r, true)).Append((Rounds[0], false)))
		{
			TermFactory terms = CreateTerms(EngineLimits.Default with { TermWork = budget.Work });
			try
			{
				IPaths paths = areAll ? new AllPaths(terms, HasHandlers(recovered, original) ? budget.PathsWithHandlers : budget.Paths) : new SampledPaths(terms, budget.SampledPaths);
				return Compare(method, recovered, original, isExpandedInRecovered, isExpandedInOriginal, terms, paths, rounds);
			}
			catch (StubException exception) when (exception.Reason is StubReason.WorkLimit or StubReason.TermLimit or StubReason.TermDepthLimit)
			{
				limit = exception.Message;
			}
			finally
			{
				work += terms.Work;
			}
		}
		return new Verdict(limit, "", null);
	}

	private TermFactory CreateTerms(EngineLimits limits)
	{
		return new TermFactory(limits) { ComputeNumber = isRecompiled ? TermEvaluator.ComputeConstant : null };
	}

	/// <summary>
	/// Goes through all pairs of paths until the terms show a difference.
	/// </summary>
	private Verdict Compare(ManagedMethod method, ComparedBody recovered, ComparedBody original, Func<ManagedMethod, bool> isExpandedInRecovered, Func<ManagedMethod, bool> isExpandedInOriginal, TermFactory terms, IPaths paths, int rounds)
	{
		// One of two loops that do the same can come to its start more often, for example because it is tested at the end.
		int moreRounds = 2 * rounds + 4;
		SortedSet<string> names = new(StringComparer.Ordinal);
		string? difference = null;
		bool isUnfinished = false;
		bool isBaseLater = false;
		bool hasHandlers = HasHandlers(recovered, original);
		int[] exceptions = new int[2];
		while (difference is null && paths.MoveNext())
		{
			exceptions.AsSpan().Clear();
			BodyRun a = Start(terms, method, recovered, isExpandedInRecovered, _ => paths);
			Continue(a, rounds, 0);
			BodyRun b = Start(terms, method, original, isExpandedInOriginal, _ => paths);
			Continue(b, a.Exit is null ? rounds : moreRounds, 1);
			if (b.Exit is not null)
			{
				Continue(a, moreRounds, 0);
			}
			names.UnionWith(b.Expansion.Expanded.Select(m => m.ToString()));
			usedCode.UnionWith(a.Expansion.Expanded.Concat(b.Expansion.Expanded).Select(m => m.Definition));
			if (isRecompiled && EndsInStandIn(recovered, a) && EndsInStandIn(original, b))
			{
				// What follows is unknown, and both could do something else there.
				throw new StubException(StubReason.UnresolvedMetadata, "the code of a called method only stands for something that the runtime does");
			}
			bool isPathUnfinished = a.Exit is null && b.Exit is null;
			isUnfinished |= isPathUnfinished;
			(IReadOnlyList<Effect> effectsA, Term? valueA) = Arrange(terms, method, recovered, a, paths.Conditions, out int earlyA);
			(IReadOnlyList<Effect> effectsB, Term? valueB) = Arrange(terms, method, original, b, paths.Conditions, out int earlyB);
			isBaseLater |= earlyA != earlyB;
			difference = TraceComparer.FindDifference(terms, paths.Conditions, effectsA, effectsB, isPathUnfinished)
				?? FindDifference(paths.Conditions, a.Exit, valueA, b.Exit, valueB);
			if (recovered.Entry is not null)
			{
				stateMachine?.AddExit(paths.Conditions, a, b);
			}
		}
		string? limit = !paths.AreAll ? $"{budget.SampledPaths} paths"
			: isUnfinished ? $"{rounds} rounds"
			: isBaseLater ? "if no method that the base constructor calls looks at the fields of this class"
			: null;
		return new Verdict(difference, string.Join(", ", names), limit);

		void Continue(BodyRun run, int maximumRounds, int side)
		{
			if (hasHandlers)
			{
				// Every effect can throw, and both bodies do it at the same one. An object that only one compiler makes is not among them.
				run.Continue(maximumRounds, (effect, _) => !HiddenObjects.IsHidden(effect) && paths.Decide(terms.Symbol(int.MaxValue, exceptions[side]++, 1, null)));
			}
			else
			{
				run.Continue(maximumRounds);
			}
		}
	}

	/// <summary>
	/// Whether a body ends because code in place of a call throws an exception that says that nobody should have come there.
	/// </summary>
	private static bool EndsInStandIn(ComparedBody side, BodyRun run)
	{
		return run.Exit is { Kind: IlExitKind.Throw, Value: { } value }
			&& run.Recorder.Effects.Any(e => e.Kind is EffectKind.Allocate && e.Result == value && e.Type?.Definition is { } type && StandInBodies.IsStandInException(type.Namespace, type.Name))
			&& !StandInBodies.CreatesStandInException(side.Body);
	}

	/// <summary>
	/// Whether it matters where an exception is thrown.
	/// </summary>
	private static bool HasHandlers(ComparedBody recovered, ComparedBody original)
	{
		return recovered.Body.ExceptionHandlers.Count > 0 || original.Body.ExceptionHandlers.Count > 0;
	}

	/// <summary>
	/// Brings what a body does with things that nobody else sees into one form.
	/// </summary>
	private (IReadOnlyList<Effect> Effects, Term? Result) Arrange(TermFactory terms, ManagedMethod method, ComparedBody side, BodyRun run, PathConditions conditions, out int early)
	{
		IReadOnlyList<Effect> effects = run.Effects;
		Term? result = run.Exit?.Value;
		early = 0;
		if (isRecompiled)
		{
			(effects, result) = HiddenObjects.Renumber(terms, Arrange(method, side, effects, result, terms, t => t.IsZero, out early), result);
			(effects, result) = JoinedText.Apply(terms, conditions, effects, result);
		}
		return HiddenVariables.Normalize(terms, effects, result);
	}

	private static List<Effect> Arrange(ManagedMethod method, ComparedBody side, IReadOnlyList<Effect> effects, Term? result, TermFactory? terms, Predicate<Term> isZero, out int early)
	{
		return HiddenObjects.Arrange(FreshMemory.Simplify(method, effects, !side.ZeroFields.IsEmpty, terms, isZero, out early), result, IsInvisible);

		bool IsInvisible(Term address)
		{
			return (side.Entry is { } entry && entry.Fields.IsVariable(address)) || address is { Kind: TermKind.FieldAddress, Tag: ManagedField field } && MatchedMembers.IsOnlyInRecovered(field);
		}
	}

	private string? FindDifference(PathConditions conditions, IlExit? a, Term? valueA, IlExit? b, Term? valueB)
	{
		if (a is null || b is null)
		{
			return a == b ? null : $"{(a is null ? "the recovered body" : "the original")} makes more rounds than the other one";
		}
		valueA = valueA is null ? null : conditions.Apply(valueA);
		valueB = valueB is null ? null : conditions.Apply(valueB);
		return GetKind(a) != GetKind(b) || valueA != valueB
			? $"{a.Kind} {valueA?.ToString() ?? "nothing"} instead of {b.Kind} {valueB?.ToString() ?? "nothing"}"
			: null;
	}

	/// <summary>
	/// How a method ends for its caller. An exception that goes on behind an empty <c>finally</c> is the same as one without it.
	/// </summary>
	private IlExitKind GetKind(IlExit exit)
	{
		return isRecompiled && exit.Kind is IlExitKind.Rethrow ? IlExitKind.Throw : exit.Kind;
	}

	/// <summary>
	/// Runs both bodies in the same states and describes the first one that they leave differently, or returns null.
	/// </summary>
	private string? FindContradiction(ManagedMethod method, ComparedBody recovered, ComparedBody original, Func<ManagedMethod, bool> isExpandedInRecovered, Func<ManagedMethod, bool> isExpandedInOriginal)
	{
		ImmutableArray<UInt128> constants = [.. FindConstants(recovered.Body).Concat(FindConstants(original.Body)).Distinct().Order()];
		int unfinished = 0;
		bool hasHandlers = HasHandlers(recovered, original);
		for (int seed = 0; seed < budget.States && unfinished < MaximumUnfinishedStates; seed++)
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
			if (isDifferent && (isRecompiled ? !EndWithWrongType(a, b, index) : !IsExplained(a, b)))
			{
				return $"in state {state}: \"{a.ElementAtOrDefault(index) ?? "nothing"}\" instead of \"{b.ElementAtOrDefault(index) ?? "nothing"}\"";
			}
		}
		return null;

		// The trace and whether the body has ended, or null if the state says nothing because a local matters whose address is known elsewhere.
		(List<string> Trace, bool IsEnd)? RunIn(int state, ComparedBody side, Func<ManagedMethod, bool> isExpanded)
		{
			List<ConcreteValues> values = [];
			TermFactory terms = CreateTerms(concreteLimits);
			BodyRun run = Start(terms, method, side, isExpanded, recorder =>
			{
				values.Add(new ConcreteValues(this.original, layout, recorder, constants, state, isRecompiled));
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
			work += terms.Work;
			IReadOnlyList<Effect> effects = isRecompiled ? Arrange(method, side, run.Effects, run.Exit?.Value, null, t => t.IsZero || (t.Type is not { Kind: ManagedTypeKind.Struct } && values[^1].Evaluate(t) == UInt128.Zero), out _) : run.Effects;
			List<string> trace = ConcreteTrace.Create(values[^1], method, effects, run.Exit is null ? null : run.Exit with { Kind = GetKind(run.Exit) }, run.Thrown);
			return values.Any(v => v.UsesVariables) ? null : (trace, run.Exit is not null);
		}
	}

	/// <summary>
	/// Whether two traces are the same until both end because an object has the wrong type. The state made that object up, and no game is made
	/// for that, so it does not matter which fields have a new value by then. The decompiler can cast an object earlier than the game, if
	/// C# does not allow the access to a field otherwise.
	/// </summary>
	private static bool EndWithWrongType(List<string> a, List<string> b, int index)
	{
		return a.Count == b.Count && index == a.Count - 1 && IsWrongType(a[index]) && IsWrongType(b[index]);

		static bool IsWrongType(string ending) => ending.StartsWith($"throws {RuntimeException.InvalidCast}", StringComparison.Ordinal);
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
						if (isRecompiled && (KnownCalls.FindConstructor(original, callee) ?? KnownCalls.FindEnter(original, callee)) is { } meant)
						{
							Add(meant);
						}
						if (instruction.OpCode.Code is CilCode.Callvirt && FindReached(callee, previous, caller) is { } reached)
						{
							Add(reached);
						}
					}
					previous = instruction;
				}

				void Add(ManagedMethod found)
				{
					if (result.Add(found) && FindCode(found) is { } body)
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
	/// What a method does, or null if nobody knows.
	/// </summary>
	private CilMethodBody? FindCode(ManagedMethod method)
	{
		return hasKnownCode.Invoke(method.Definition) ? method.Definition.CilMethodBody : null;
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

	private BodyRun Start(TermFactory terms, ManagedMethod method, ComparedBody side, Func<ManagedMethod, bool> isExpanded, Func<EffectRecorder, IIlDecisions> createDecisions)
	{
		IIlDecisions? current = null;
		KnownCalls? knownCalls = isRecompiled ? new KnownCalls(original, c => current!.Decide(c)) : null;
		CallExpansion expansion = new(CreateContext([]), m => hasKnownCode.Invoke(m.Definition) && isExpanded(m), method, knownCalls);
		return new BodyRun(expansion, CreatePart, CreateState);

		IlState CreateState()
		{
			IlContext context = expansion.Context;
			Term? container = method.IsStatic ? null : terms.Argument(0, method.ArgumentTypes[0]);
			foreach (ManagedField field in side.ZeroFields)
			{
				context.Memory.Store(0, terms.FieldAddress(container, field), field.Type, context.Memory.GetZero(field.Type));
			}
			if (side.Entry is { } entry)
			{
				context.Memory.Store(0, terms.FieldAddress(container, entry.Fields.State), entry.Fields.State.Type, terms.SignedConstant(entry.State, 32));
			}
			return expansion.CreateState(method, side.Body, side.Locals, [.. method.ArgumentTypes.Select((t, i) => terms.Argument(i, t))], side.IsOriginal);
		}

		IlContext CreateContext(IReadOnlyList<Term> exceptions)
		{
			EffectRecorder recorder = new(terms, 0, EntryFacts.GetNonNull(method, terms).Concat(exceptions), EntryFacts.GetInitializedClasses(method))
			{
				IsCountedApart = isRecompiled ? HiddenObjects.IsHidden : null,
				IsPrivate = side.Entry is null ? null : side.Entry.Fields.IsPrivate,
			};
			return new IlContext(original, members, layout, terms, recorder, true);
		}

		BodyRunPart CreatePart(CallExpansion expansion, IReadOnlyList<Term> exceptions)
		{
			IlContext context = CreateContext(exceptions);
			expansion.Context = context;
			current = createDecisions(context.Recorder);
			if (isRecompiled)
			{
				current = new DelegateCaches(current);
			}
			return new BodyRunPart(terms, original, context.Recorder, new IlEvaluator(context, current, new HashSet<int>(), expansion));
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
