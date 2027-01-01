using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;

/// <summary>
/// The proof for one body.
/// </summary>
/// <remarks>
/// <para>
/// It shows, for every cut point and every path through the IL behind it, that both sides have the same effects, leave the block the
/// same way and arrive at the next cut point in the state that it claims. By induction over the cut points, both sides then do the
/// same forever: each step starts in a state that the step before has shown. A step goes through at least one instruction and one
/// block and through finitely many of both, so one side never ends exactly if the other one never ends.
/// </para>
/// <para>
/// The IL runs with the facts and the parameters of the machine code block, and both evaluators number their results in the same way.
/// So nothing has to be matched up: equal values are the same objects.
/// </para>
/// </remarks>
internal sealed class BodyProof
{
	private readonly ManagedModel model;
	private readonly ITypeLayout layout;
	private readonly IAccessRules accessRules;
	private readonly ICalleeSummaries summaries;
	private readonly InliningOrder? order;
	private readonly LiftedMethod method;
	private readonly TermFactory terms;
	private readonly IlCode code;
	private readonly Witness witness;
	private readonly ModelMembers members;
	private readonly ImmutableArray<ManagedType> locals;
	private readonly HashSet<int> emptyCalls;
	private readonly Dictionary<int, ImmutableArray<CalleeFrame>> inlinedCalls;
	private readonly IReadOnlySet<ManagedMethod> machineCalls;
	private readonly bool expandsAccessors;
	private readonly HashSet<int> visited = [];
	private CheckResult? nameProblem;
	private CutPointMap? cutPoints;

	/// <summary>
	/// Prepares the proof.
	/// </summary>
	/// <param name="model">The types and members of the game.</param>
	/// <param name="layout">The leaves of structures.</param>
	/// <param name="accessRules">Which members C# code may name.</param>
	/// <param name="summaries">Which methods do nothing.</param>
	/// <param name="order">Which methods the body may call although the machine code does not, or null for any.</param>
	/// <param name="method">The machine code.</param>
	/// <param name="body">The IL.</param>
	/// <param name="expandsAccessors">Whether the code of auto-property accessors takes the place of all their calls in the IL.</param>
	/// <exception cref="IlEvaluationException">The IL is not valid.</exception>
	public BodyProof(ManagedModel model, ITypeLayout layout, IAccessRules accessRules, ICalleeSummaries summaries, InliningOrder? order, LiftedMethod method, GeneratedBody body, bool expandsAccessors)
	{
		this.expandsAccessors = expandsAccessors;
		this.model = model;
		this.layout = layout;
		this.accessRules = accessRules;
		this.summaries = summaries;
		this.order = order;
		this.method = method;
		terms = method.Terms;
		code = new IlCode(body.Body, true);
		witness = body.Witness;
		members = new ModelMembers(model);
		locals = [.. body.Body.LocalVariables.Select(l => members.GetType(l.VariableType, method.Method))];
		emptyCalls = [.. witness.EmptyCalls];
		inlinedCalls = witness.InlinedCalls.Distinct().ToDictionary(i => i, i => witness.Frames.FirstOrDefault(f => f.Instruction == i)?.Frames ?? []);
		machineCalls = inlinedCalls.Count > 0 ? CalleeReplay.FindCalls(method) : ImmutableHashSet<ManagedMethod>.Empty;
	}

	/// <summary>
	/// Shows everything or says what cannot be shown. <see cref="ProofObligation.AccessibleMembers"/> comes last: a body that only fails
	/// that one does the same as the machine code.
	/// </summary>
	/// <exception cref="IlEvaluationException">The IL is not valid or not understood.</exception>
	public CheckResult Run()
	{
		if (WitnessRules.FindProblem(method, code, locals, witness) is { } witnessProblem)
		{
			return CheckResult.Rejected(ProofObligation.WitnessShape, witnessProblem);
		}
		cutPoints = new CutPointMap(witness.CutPoints);
		if (IlCycles.FindUncut(code, cutPoints.Instructions) is { } instruction)
		{
			return CheckResult.Rejected(ProofObligation.CutCycles, $"instruction {instruction} repeats without a cut point");
		}
		if (FindUnknownFactOnEntry() is { } fact)
		{
			return CheckResult.Rejected(ProofObligation.EntryFacts, fact);
		}
		if (locals.FirstOrDefault(t => !accessRules.CanAccess(method.Method, t)) is { } local)
		{
			nameProblem = CheckResult.Rejected(ProofObligation.AccessibleMembers, local.ToString());
		}
		foreach (CutPoint start in witness.CutPoints)
		{
			// The code of a call that the machine code does not have can test a reference of which the machine code knows that it is not null.
			// Whatever a block knows is shown wherever the machine code enters it.
			LiftedBlock block = method.Blocks[start.Block];
			IlPaths paths = new(terms, inlinedCalls.Count == 0 ? block.KnownConditions : PathConditions.CreateInitial(terms, block.KnownConditions, block.KnownNonNull));
			while (paths.MoveNext())
			{
				if (CheckPath(start, paths, cutPoints) is { } problem)
				{
					return problem;
				}
			}
		}
		for (int i = 0; i < code.Instructions.Length; i++)
		{
			if (!visited.Contains(i))
			{
				return CheckResult.Rejected(ProofObligation.ValidBody, $"instruction {i} is never reached");
			}
		}
		if ((ClosureRules.FindProblem(code.Body) ?? CachedLambdaRules.FindProblem(method.Method.Definition, code.Body) ?? IteratorStartRules.FindProblem(method.Method.Definition, code.Body)) is { } closure)
		{
			nameProblem ??= CheckResult.Rejected(ProofObligation.AccessibleMembers, closure);
		}
		return nameProblem ?? CheckResult.Accepted;
	}

	/// <summary>
	/// Shows everything about one path from a cut point, or returns what cannot be shown.
	/// </summary>
	private CheckResult? CheckPath(CutPoint start, IlPaths paths, CutPointMap cutPoints)
	{
		LiftedBlock block = method.Blocks[start.Block];
		EffectRecorder recorder = new(terms, block.Index, block.KnownNonNull, block.InitializedClasses, block.KnownConditions);
		IlContext context = new(model, members, layout, terms, recorder);
		IlState state = CreateState(start, context);
		IIlExpansion? expansion = expandsAccessors ? new AccessorExpansion(context) : inlinedCalls.Count > 0 ? new WitnessedExpansion(method, context, paths, summaries, order, layout, inlinedCalls, machineCalls) : null;
		IlExit exit = new IlEvaluator(context, paths, emptyCalls, expansion).Run(state, cutPoints.Instructions, visited);
		// This can add conditions to the path, so it comes before everything that uses them.
		MachineWalk walk = new(method, block.Index, cutPoints, paths, IsEmptyConstructor);
		CheckResult? walkProblem = walk.Run(recorder.Effects, exit);

		if (CheckMembers(block, context, paths.Conditions) is { } memberProblem)
		{
			return memberProblem;
		}
		if (FindUndefined(recorder.Effects, exit) is { } undefined)
		{
			return CheckResult.Rejected(ProofObligation.DefinedValues, undefined);
		}
		if (walkProblem is not null)
		{
			return walkProblem;
		}
		if (FindWrongHandler(paths.Conditions, walk, exit) is { } handlerProblem)
		{
			return handlerProblem;
		}
		if (FindHalfWrittenVariable(context.Trace, walk) is { } variable)
		{
			return CheckResult.Rejected(ProofObligation.SameHandlers, $"a constructor that throws has already changed variable {variable}");
		}
		if (walk.HasThrown)
		{
			// There is no exception handler, so this is how the method ends on both sides.
			return null;
		}
		// Both sides have done the same, so what one of them has learned holds for the other one, too.
		PathConditions conditions = EffectComparer.Learn(paths.Conditions, recorder.Effects);
		return walk.Arrival is null ? CheckEnd(conditions, walk, exit) : CheckArrival(conditions, walk, state, exit);
	}

	/// <summary>
	/// Whether an effect only calls another constructor for the object, and that one does nothing. If the witness says that the IL has a
	/// call that the machine code does not have there, the machine code can have it somewhere else.
	/// </summary>
	private bool IsEmptyConstructor(Effect effect)
	{
		return emptyCalls.Count > 0
			&& method.Method.IsInstanceConstructor
			&& effect is { Kind: EffectKind.Call, Method: { IsInstanceConstructor: true } constructor, Arguments: [Term self] }
			&& self == terms.Argument(0, method.Method.ArgumentTypes[0])
			&& summaries.IsEmpty(constructor);
	}

	/// <summary>
	/// The state in which the IL starts a block: what the witness claims, and nothing else.
	/// </summary>
	private IlState CreateState(CutPoint cutPoint, IlContext context)
	{
		bool isZero = cutPoint.Block == 0 && code.Body.InitializeLocals;
		ImmutableArray<IlSlot>.Builder slots = ImmutableArray.CreateBuilder<IlSlot>(locals.Length);
		for (int i = 0; i < locals.Length; i++)
		{
			ManagedType type = locals[i];
			if (FindVariable(i) is { } variable)
			{
				slots.Add(new IlSlot(type, terms.VariableAddress(variable, type)));
				continue;
			}
			Term value = FindClaim(cutPoint, i) ?? (isZero ? context.Memory.GetZero(type) : context.Memory.GetUndefined(type));
			slots.Add(new IlSlot(type, context.FromLocation(value, type)));
		}
		ImmutableArray<ManagedType> types = method.Method.ArgumentTypes;
		ImmutableArray<IlSlot> arguments = [.. types.Select((type, i) => new IlSlot(type, GetArgument(i)))];
		IlState state = new(method.Method, code, cutPoint.Instruction, arguments, slots.MoveToImmutable()) { Incoming = method.Blocks[cutPoint.Block].Exception };
		state.Handlers.AddRange(cutPoint.Handlers);
		return state;
	}

	/// <summary>
	/// The variable of the frame that a local stands for, or null. There are only a few, and every path asks for all of them.
	/// </summary>
	private int? FindVariable(int local)
	{
		foreach (VariableBinding binding in witness.Variables)
		{
			if (binding.Local == local)
			{
				return binding.Variable;
			}
		}
		return null;
	}

	private static Term? FindClaim(CutPoint cutPoint, int local)
	{
		foreach (LocalBinding binding in cutPoint.Locals)
		{
			if (binding.Local == local)
			{
				return binding.Value;
			}
		}
		return null;
	}

	private IlValue GetArgument(int index)
	{
		ManagedType type = method.Method.ArgumentTypes[index];
		return IlConversions.FromLocation(terms, terms.Argument(index, type), type);
	}

	/// <summary>
	/// Checks the rules about members and calls, which do not depend on the machine code.
	/// </summary>
	private CheckResult? CheckMembers(LiftedBlock block, IlContext context, PathConditions conditions)
	{
		bool isInitializer = block.Index == 0 && method.Method.IsInstanceConstructor && method.Method.Owner.Kind is ManagedTypeKind.Reference;
		foreach (IlMemberUse use in context.Trace.Members)
		{
			bool isOwn = use.Caller == method.Method;
			if (isOwn && use is { Code: CilCode.Call, Member: ManagedMethod { IsInstanceConstructor: true, Owner.Kind: ManagedTypeKind.Reference } })
			{
				isInitializer = false;
			}
			if (!MemberRules.IsAccessible(accessRules, use, isInitializer && isOwn))
			{
				// This says nothing about what the body does, so whoever asks gets to know everything else first.
				nameProblem ??= CheckResult.Rejected(ProofObligation.AccessibleMembers, use.Member.ToString()!);
			}
			if (MemberRules.FindProblemWithDirectCall(model, terms, conditions, use) is { } callProblem)
			{
				return CheckResult.Rejected(ProofObligation.ValidBody, callProblem);
			}
		}
		if (ConstructorRules.FindProblem(model, terms, method.Method, block.Index == 0, context.Trace.ConstructorCalls, context.Recorder.Effects) is { } problem)
		{
			return CheckResult.Rejected(ProofObligation.ConstructorChain, problem);
		}
		return context.Trace.SkippedCalls.FirstOrDefault(m => !summaries.IsEmpty(m) && !ConstructorRules.ShowsThatBaseIsEmpty(model, summaries, method, m)) is { } callee
			? CheckResult.Rejected(ProofObligation.EmptyCall, callee.ToString())
			: null;
	}

	/// <summary>
	/// Compares a return or a throw.
	/// </summary>
	private static CheckResult? CheckEnd(PathConditions conditions, MachineWalk walk, IlExit exit)
	{
		BlockExitKind kind = exit.Kind switch
		{
			IlExitKind.Return => BlockExitKind.Return,
			IlExitKind.Rethrow => BlockExitKind.Rethrow,
			_ => BlockExitKind.Throw,
		};
		Term? expected = walk.Result is null ? null : conditions.Apply(walk.Result);
		Term? actual = exit.Value is null ? null : conditions.Apply(exit.Value);
		// IL can only name the exception that the handler has caught by passing it on, and the value shows that it is this one.
		return (kind == walk.Ending || (kind is BlockExitKind.Rethrow && walk.HasNoSource)) && expected == actual
			? null
			: CheckResult.Rejected(ProofObligation.SameResult, $"{kind} {actual?.ToString() ?? "nothing"} instead of {walk.Ending} {expected?.ToString() ?? "nothing"}");
	}

	/// <summary>
	/// Shows that everything holds that the next cut point claims about the IL.
	/// </summary>
	private CheckResult? CheckArrival(PathConditions conditions, MachineWalk walk, IlState state, IlExit exit)
	{
		if (state.StackDepth > 0)
		{
			return CheckResult.Rejected(ProofObligation.WitnessShape, $"{state.StackDepth} values on the stack at instruction {exit.Instruction}");
		}
		for (int i = 0; i < state.Arguments.Length; i++)
		{
			if (state.Arguments[i].Value != GetArgument(i))
			{
				return CheckResult.Rejected(ProofObligation.SameLocals, $"argument {i} is changed at instruction {exit.Instruction}");
			}
		}
		foreach (LocalBinding binding in walk.Arrival!.Locals)
		{
			ManagedType type = locals[binding.Local];
			IlValue expected = IlConversions.FromLocation(terms, walk.Resolve(binding.Value), type);
			IlValue actual = state.Locals[binding.Local].Value!;
			if (conditions.Apply(actual.Term) != conditions.Apply(expected.Term))
			{
				return CheckResult.Rejected(ProofObligation.SameLocals, $"local {binding.Local} holds {actual.Term} instead of {expected.Term} at instruction {exit.Instruction}");
			}
		}
		return FindWrongOpenHandler(conditions, state.Handlers, walk.Arrival.Handlers, walk.Resolve) is { } problem
			? CheckResult.Rejected(ProofObligation.SameHandlers, $"{problem} at instruction {exit.Instruction}")
			: null;
	}

	/// <summary>
	/// Shows that an exception from any effect, and one that is thrown at the end, goes to the same handler on both sides and finds
	/// there what the cut point of the handler claims.
	/// </summary>
	/// <remarks>
	/// Only the branches count that both sides have taken. What the method has learned because an effect did not throw is not known to a
	/// handler. The branches are taken both ways, so whatever is equal under each of their conditions is always equal.
	/// </remarks>
	private CheckResult? FindWrongHandler(PathConditions conditions, MachineWalk walk, IlExit exit)
	{
		foreach ((ExceptionWay? expected, ExceptionWay? actual) in walk.Ways)
		{
			if (FindWrongHandler(conditions, (MachineExceptionWay?)expected, (IlExceptionWay?)actual) is { } problem)
			{
				return CheckResult.Rejected(ProofObligation.SameHandlers, problem);
			}
		}
		return walk.Arrival is null && walk.Ending is BlockExitKind.Throw or BlockExitKind.Rethrow && exit.Kind is IlExitKind.Throw or IlExitKind.Rethrow
			&& FindWrongHandler(conditions, (MachineExceptionWay?)walk.EndWay, (IlExceptionWay?)exit.Way) is { } endProblem
				? CheckResult.Rejected(ProofObligation.SameHandlers, endProblem)
				: null;
	}

	/// <summary>
	/// A variable that a handler reads although the constructor that throws has worked on it, or null. The source still has the old value there.
	/// </summary>
	private int? FindHalfWrittenVariable(IlTrace trace, MachineWalk walk)
	{
		foreach ((int variable, ExceptionWay way) in trace.FilledVariables.Where(f => walk.Ways.Any(w => ExceptionWay.AreSame(w.Actual, f.Way))))
		{
			if (witness.CutPoints.Any(c => c.Instruction == ((IlExceptionWay)way).Dispatch && DeadFrameStores.IsUsedFrom(method, c.Block, variable)))
			{
				return variable;
			}
		}
		return null;
	}

	private string? FindWrongHandler(PathConditions conditions, MachineExceptionWay? expected, IlExceptionWay? actual)
	{
		if (expected is null || actual is null)
		{
			return expected is null && actual is null ? null
				: expected is null ? $"an exception goes to block {code.Regions.FindDispatch(actual!.Dispatch)} of the IL and not out of the method"
				: $"an exception leaves the method and does not go to the handler in block {expected.Block}";
		}
		if (cutPoints!.Find(expected.Block, actual.Dispatch) is not { } cutPoint)
		{
			return $"nothing connects the handler in block {expected.Block} with block {code.Regions.FindDispatch(actual.Dispatch)} of the IL";
		}
		for (int i = 0; i < actual.Arguments.Length; i++)
		{
			if (actual.Arguments[i] != GetArgument(i))
			{
				return $"argument {i} is changed when an exception is thrown";
			}
		}
		LiftedBlock handler = method.Blocks[expected.Block];
		Dictionary<Term, Term> parameters = [];
		for (int i = 0; i < handler.Parameters.Length; i++)
		{
			parameters.Add(handler.Parameters[i], expected.Arguments[i]);
		}
		foreach (LocalBinding binding in cutPoint.Locals)
		{
			IlValue value = IlConversions.FromLocation(terms, terms.Substitute(binding.Value, parameters), locals[binding.Local]);
			IlValue found = actual.Locals[binding.Local]!;
			if (conditions.Apply(found.Term) != conditions.Apply(value.Term))
			{
				return $"local {binding.Local} holds {found.Term} instead of {value.Term} when an exception is thrown";
			}
		}
		return FindWrongOpenHandler(conditions, actual.Handlers, cutPoint.Handlers, t => terms.Substitute(t, parameters));
	}

	/// <summary>
	/// Describes the first open handler that is not the one that a cut point claims, or returns null.
	/// </summary>
	private static string? FindWrongOpenHandler(PathConditions conditions, IReadOnlyList<OpenHandler> actual, ImmutableArray<OpenHandler> expected, Func<Term, Term> resolve)
	{
		if (actual.Count != expected.Length)
		{
			return $"{actual.Count} open handlers instead of {expected.Length}";
		}
		for (int i = 0; i < expected.Length; i++)
		{
			// A catch block never has a target, so a claim without both says nothing about its exception.
			bool isSame = actual[i].Region == expected[i].Region && actual[i].Clause == expected[i].Clause && actual[i].Target == expected[i].Target
				&& (expected[i] is { Exception: null, Target: -1 } || (actual[i].Exception is { } exception
					? expected[i].Exception is { } claimed && conditions.Apply(exception) == conditions.Apply(resolve(claimed))
					: expected[i].Exception is null));
			if (!isSame)
			{
				return $"{actual[i]} is open instead of {expected[i]}";
			}
		}
		return null;
	}

	private string? FindUnknownFactOnEntry()
	{
		LiftedBlock entry = method.Blocks[0];
		return entry.KnownNonNull.Except(EntryFacts.GetNonNull(method.Method, terms)).FirstOrDefault()?.ToString()
			?? entry.InitializedClasses.Except(EntryFacts.GetInitializedClasses(method.Method)).FirstOrDefault()?.ToString()
			?? entry.KnownConditions.FirstOrDefault()?.ToString();
	}

	private static string? FindUndefined(IReadOnlyList<Effect> effects, IlExit exit)
	{
		foreach (Effect effect in effects)
		{
			if (effect.Arguments.Any(a => a.Contains(TermContents.Inexpressible)))
			{
				return effect.ToString();
			}
		}
		return exit.Value is not null && exit.Value.Contains(TermContents.Inexpressible) ? exit.Value.ToString() : null;
	}
}
