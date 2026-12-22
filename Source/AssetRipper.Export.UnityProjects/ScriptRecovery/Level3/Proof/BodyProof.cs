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
/// It shows, for every block and every path through its IL, that both sides have the same effects, leave the block the same way and
/// arrive at the next cut point in the state that it claims. By induction over the cut points, both sides then do the same forever:
/// each step starts in a state that the step before has shown.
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
	private readonly LiftedMethod method;
	private readonly TermFactory terms;
	private readonly IlCode code;
	private readonly Witness witness;
	private readonly ModelMembers members;
	private readonly ImmutableArray<ManagedType> locals;
	private readonly Dictionary<int, int> blocks = [];
	private readonly HashSet<int> emptyCalls;
	private readonly HashSet<int> inlinedCalls;
	private readonly bool expandsAccessors;
	private readonly HashSet<int> visited = [];
	private CheckResult? nameProblem;

	/// <summary>
	/// Prepares the proof.
	/// </summary>
	/// <param name="model">The types and members of the game.</param>
	/// <param name="layout">The leaves of structures.</param>
	/// <param name="accessRules">Which members C# code may name.</param>
	/// <param name="summaries">Which methods do nothing.</param>
	/// <param name="method">The machine code.</param>
	/// <param name="body">The IL.</param>
	/// <param name="expandsAccessors">Whether the code of auto-property accessors takes the place of all their calls in the IL.</param>
	/// <exception cref="IlEvaluationException">The IL is not valid.</exception>
	public BodyProof(ManagedModel model, ITypeLayout layout, IAccessRules accessRules, ICalleeSummaries summaries, LiftedMethod method, GeneratedBody body, bool expandsAccessors)
	{
		this.expandsAccessors = expandsAccessors;
		this.model = model;
		this.layout = layout;
		this.accessRules = accessRules;
		this.summaries = summaries;
		this.method = method;
		terms = method.Terms;
		code = new IlCode(body.Body);
		witness = body.Witness;
		members = new ModelMembers(model);
		locals = [.. body.Body.LocalVariables.Select(l => members.GetType(l.VariableType, method.Method))];
		emptyCalls = [.. witness.EmptyCalls];
		inlinedCalls = [.. witness.InlinedCalls];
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
		foreach (CutPoint cutPoint in witness.CutPoints)
		{
			blocks.Add(cutPoint.Instruction, cutPoint.Block);
		}
		HashSet<int> cutPoints = [.. blocks.Keys];
		if (IlCycles.FindUncut(code, cutPoints) is { } instruction)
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
		foreach (LiftedBlock block in method.Blocks)
		{
			IlPaths paths = new(terms);
			while (paths.MoveNext())
			{
				if (CheckPath(block, paths, cutPoints) is { } problem)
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
		return nameProblem ?? CheckResult.Accepted;
	}

	/// <summary>
	/// Shows everything about one path from the cut point of a block, or returns what cannot be shown.
	/// </summary>
	private CheckResult? CheckPath(LiftedBlock block, IlPaths paths, HashSet<int> cutPoints)
	{
		EffectRecorder recorder = new(terms, block.Index, block.KnownNonNull, block.InitializedClasses);
		IlContext context = new(model, members, layout, terms, recorder);
		IlState state = CreateState(block, context);
		AccessorExpansion? expansion = expandsAccessors || inlinedCalls.Count > 0 ? new AccessorExpansion(context, expandsAccessors ? null : inlinedCalls) : null;
		IlExit exit = new IlEvaluator(context, paths, emptyCalls, expansion).Run(state, cutPoints, visited);

		if (CheckMembers(block, context, paths.Conditions) is { } memberProblem)
		{
			return memberProblem;
		}
		if (FindUndefined(recorder.Effects, exit) is { } undefined)
		{
			return CheckResult.Rejected(ProofObligation.DefinedValues, undefined);
		}
		if (EffectComparer.FindDifference(paths.Conditions, block.Effects, recorder.Effects) is { } difference)
		{
			return CheckResult.Rejected(ProofObligation.SameEffects, difference);
		}
		return exit.Kind is IlExitKind.CutPoint
			? CheckArrival(block, paths.Conditions, recorder, state, exit)
			: CheckEnd(block, paths.Conditions, exit);
	}

	/// <summary>
	/// The state in which the IL starts a block: what the witness claims, and nothing else.
	/// </summary>
	private IlState CreateState(LiftedBlock block, IlContext context)
	{
		CutPoint cutPoint = witness.CutPoints[block.Index];
		Dictionary<int, Term> claims = cutPoint.Locals.ToDictionary(b => b.Local, b => b.Value);
		Dictionary<int, int> variables = witness.Variables.ToDictionary(b => b.Local, b => b.Variable);
		bool isZero = block.Index == 0 && code.Body.InitializeLocals;
		ImmutableArray<IlSlot>.Builder slots = ImmutableArray.CreateBuilder<IlSlot>(locals.Length);
		for (int i = 0; i < locals.Length; i++)
		{
			ManagedType type = locals[i];
			if (variables.TryGetValue(i, out int variable))
			{
				slots.Add(new IlSlot(type, terms.VariableAddress(variable, type)));
				continue;
			}
			if (!claims.TryGetValue(i, out Term? value))
			{
				value = isZero ? context.Memory.GetZero(type) : context.Memory.GetUndefined(type);
			}
			slots.Add(new IlSlot(type, context.FromLocation(value, type)));
		}
		ImmutableArray<ManagedType> types = method.Method.ArgumentTypes;
		ImmutableArray<IlSlot> arguments = [.. types.Select((type, i) => new IlSlot(type, GetArgument(i)))];
		return new IlState(method.Method, code, cutPoint.Instruction, arguments, slots.MoveToImmutable());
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
		return context.Trace.SkippedCalls.FirstOrDefault(m => !summaries.IsEmpty(m)) is { } callee
			? CheckResult.Rejected(ProofObligation.EmptyCall, callee.ToString())
			: null;
	}

	/// <summary>
	/// Compares a return or a throw.
	/// </summary>
	private static CheckResult? CheckEnd(LiftedBlock block, PathConditions conditions, IlExit exit)
	{
		BlockExitKind kind = exit.Kind is IlExitKind.Return ? BlockExitKind.Return : BlockExitKind.Throw;
		if (block.Exit.Kind is not (BlockExitKind.Return or BlockExitKind.Throw))
		{
			return CheckResult.Rejected(ProofObligation.SameBranches, $"block {block.Index} ends with {block.Exit.Kind}, the IL leaves the method");
		}
		Term? expected = block.Exit.Value is null ? null : conditions.Apply(block.Exit.Value);
		Term? actual = exit.Value is null ? null : conditions.Apply(exit.Value);
		return kind == block.Exit.Kind && expected == actual
			? null
			: CheckResult.Rejected(ProofObligation.SameResult, $"{kind} {actual?.ToString() ?? "nothing"} instead of {block.Exit.Kind} {expected?.ToString() ?? "nothing"}");
	}

	/// <summary>
	/// Shows that the IL arrives at the right cut point and that everything it claims holds.
	/// </summary>
	private CheckResult? CheckArrival(LiftedBlock block, PathConditions conditions, EffectRecorder recorder, IlState state, IlExit exit)
	{
		if (state.StackDepth > 0)
		{
			return CheckResult.Rejected(ProofObligation.WitnessShape, $"{state.StackDepth} values on the stack at instruction {exit.Instruction}");
		}
		int next = blocks[exit.Instruction];
		if (FindEdge(block.Exit, conditions) is not { } edge || edge.Target != next)
		{
			return CheckResult.Rejected(ProofObligation.SameBranches, $"the IL goes from block {block.Index} to block {next}");
		}
		LiftedBlock target = method.Blocks[next];
		Dictionary<Term, Term> values = [];
		for (int i = 0; i < target.Parameters.Length; i++)
		{
			values.Add(target.Parameters[i], edge.Arguments[i]);
		}
		for (int i = 0; i < state.Arguments.Length; i++)
		{
			if (state.Arguments[i].Value != GetArgument(i))
			{
				return CheckResult.Rejected(ProofObligation.SameLocals, $"argument {i} is changed at instruction {exit.Instruction}");
			}
		}
		foreach (LocalBinding binding in witness.CutPoints[next].Locals)
		{
			ManagedType type = locals[binding.Local];
			IlValue expected = IlConversions.FromLocation(terms, terms.Substitute(binding.Value, values), type);
			IlValue actual = state.Locals[binding.Local].Value!;
			if (conditions.Apply(actual.Term) != conditions.Apply(expected.Term))
			{
				return CheckResult.Rejected(ProofObligation.SameLocals, $"local {binding.Local} holds {actual.Term} instead of {expected.Term} at instruction {exit.Instruction}");
			}
		}
		foreach (Term fact in target.KnownNonNull)
		{
			Term reference = terms.Substitute(fact, values);
			if (!recorder.KnownNonNull.Contains(reference) && !conditions.IsNotNull(reference))
			{
				return CheckResult.Rejected(ProofObligation.EntryFacts, $"{reference} may be null on the way to block {next}");
			}
		}
		return target.InitializedClasses.FirstOrDefault(t => !recorder.InitializedClasses.Contains(t)) is { } uninitialized
			? CheckResult.Rejected(ProofObligation.EntryFacts, $"{uninitialized} may not be initialized on the way to block {next}")
			: null;
	}

	/// <summary>
	/// The edge that the machine code takes on a path, or null if the path does not decide it.
	/// </summary>
	private BlockEdge? FindEdge(BlockExit exit, PathConditions conditions)
	{
		switch (exit.Kind)
		{
			case BlockExitKind.Jump:
				return exit.Edges[0];
			case BlockExitKind.Branch:
				Term condition = conditions.Apply(exit.Value!);
				return condition.IsConstant ? exit.Edges[condition.IsZero ? 1 : 0] : null;
			case BlockExitKind.Switch:
				for (int i = 0; i < exit.Edges.Length - 1; i++)
				{
					Term isCase = conditions.Apply(terms.Equal(exit.Value!, terms.Constant((UInt128)i, exit.Value!.Width)));
					if (!isCase.IsConstant)
					{
						return null;
					}
					if (!isCase.IsZero)
					{
						return exit.Edges[i];
					}
				}
				return exit.Edges[^1];
			default:
				return null;
		}
	}

	private string? FindUnknownFactOnEntry()
	{
		LiftedBlock entry = method.Blocks[0];
		return entry.KnownNonNull.Except(EntryFacts.GetNonNull(method.Method, terms)).FirstOrDefault()?.ToString()
			?? entry.InitializedClasses.Except(EntryFacts.GetInitializedClasses(method.Method)).FirstOrDefault()?.ToString();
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
