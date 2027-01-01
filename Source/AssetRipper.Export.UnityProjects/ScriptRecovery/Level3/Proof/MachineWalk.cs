using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;

/// <summary>
/// Follows the machine code from the start of a block until it is where a path through the IL has ended.
/// </summary>
/// <remarks>
/// <para>
/// The way goes through at least one block. It goes on if the IL has done more than that, or if no cut point connects the place of the
/// IL with the block that comes next. So a block that only passes on values needs no cut point, and neither does one whose IL is in the
/// middle of an expression. The number of blocks is finite, because each of them has an effect that the IL has too, or comes only once
/// between two of those.
/// </para>
/// <para>
/// A block belongs to the specification only under the facts that it states on entry, because the lifter may have left out an effect
/// because of them. They are shown here for each block that the way enters.
/// </para>
/// <para>
/// All values are in the terms of the block where the way begins, as if there were no borders between the blocks: the effects are
/// recorded once more, one block after the other, with the arguments of the edges in place of the parameters.
/// </para>
/// </remarks>
internal sealed class MachineWalk
{
	private readonly LiftedMethod method;
	private readonly bool hasHandlers;
	private readonly Dictionary<Term, Term> variableLoads = [];
	private readonly TermFactory terms;
	private readonly CutPointMap cutPoints;
	private readonly IlPaths paths;
	private readonly Predicate<Effect> isLeftOut;
	private readonly EffectRecorder recorder;
	private readonly ImmutableArray<Term> nonNull;
	private readonly bool endsAtException;
	private LiftedBlock block;
	private TermSubstitution values;

	/// <summary>
	/// The place where both sides have arrived, or null if the machine code leaves the method.
	/// </summary>
	public CutPoint? Arrival { get; private set; }

	/// <summary>
	/// How the machine code leaves the method. Only meaningful if it does.
	/// </summary>
	public BlockExitKind Ending => block.Exit.Kind;

	/// <inheritdoc cref="BlockExit.HasNoSource"/>
	public bool HasNoSource => block.Exit.HasNoSource;

	/// <summary>
	/// The return value or exception if the machine code leaves the method, or null.
	/// </summary>
	public Term? Result { get; private set; }

	/// <summary>
	/// Where an exception goes that the machine code throws at its end, or null if it leaves the method.
	/// </summary>
	public ExceptionWay? EndWay => recorder.Way;

	/// <summary>
	/// For the effects that both sides have, where an exception from one of them goes on each side.
	/// </summary>
	public IReadOnlyCollection<(ExceptionWay? Expected, ExceptionWay? Actual)> Ways { get; private set; } = [];

	/// <summary>
	/// Whether both sides have ended with the same null check, which always fails on this path.
	/// </summary>
	public bool HasThrown { get; private set; }

	/// <summary>
	/// Prepares a walk for one path.
	/// </summary>
	/// <param name="method">The machine code.</param>
	/// <param name="start">The number of the block where the walk begins. Its facts hold.</param>
	/// <param name="cutPoints">Where the witness says that both sides can meet.</param>
	/// <param name="paths">The path, which is split if the IL has not decided where the machine code goes.</param>
	/// <param name="isLeftOut">Whether an effect is a call that does nothing, so that the IL does not need to have it in the same place.</param>
	public MachineWalk(LiftedMethod method, int start, CutPointMap cutPoints, IlPaths paths, Predicate<Effect> isLeftOut)
	{
		this.isLeftOut = isLeftOut;
		this.method = method;
		hasHandlers = method.Blocks.Any(b => b.Handler is not null);
		this.cutPoints = cutPoints;
		this.paths = paths;
		terms = method.Terms;
		values = new TermSubstitution(terms);
		block = method.Blocks[start];
		nonNull = block.KnownNonNull;
		// A handler can go on after an exception, and the code behind it would not be compared then.
		endsAtException = !method.Blocks.Any(b => b.Handler is not null);
		recorder = new EffectRecorder(terms, start, block.KnownNonNull, block.InitializedClasses, block.KnownConditions);
	}

	/// <summary>
	/// Walks as far as the IL has come.
	/// </summary>
	/// <param name="effects">What the IL has done.</param>
	/// <param name="exit">Where the IL has ended.</param>
	/// <returns>What the machine code does instead, or null.</returns>
	public CheckResult? Run(IReadOnlyList<Effect> effects, IlExit exit)
	{
		HashSet<int> visited = [];
		int count = 0;
		while (true)
		{
			if (EnterProtection() is { } unknown)
			{
				return CheckResult.Rejected(ProofObligation.EntryFacts, $"{unknown} for the handler in block {block.Handler!.Target}");
			}
			if (RepeatEffects() is { } invalid)
			{
				return CheckResult.Rejected(ProofObligation.SameEffects, invalid);
			}
			BlockEdge? edge = ChooseEdge();
			EffectComparison comparison = EffectComparer.Compare(paths.Conditions, recorder.Effects, effects, nonNull, endsAtException);
			if (comparison.Difference is { } difference && (edge is null || !comparison.IsUnfinished))
			{
				return CheckResult.Rejected(ProofObligation.SameEffects, difference);
			}
			Ways = comparison.Ways;
			if (comparison.HasThrown)
			{
				HasThrown = true;
				return null;
			}
			if (edge is null)
			{
				Result = block.Exit.Value is null ? null : Resolve(block.Exit.Value);
				return exit.Kind is IlExitKind.CutPoint
					? CheckResult.Rejected(ProofObligation.SameBranches, $"block {block.Index} ends with {Ending}, the IL goes on at instruction {exit.Instruction}")
					: null;
			}
			if (comparison.Count > count)
			{
				count = comparison.Count;
				visited.Clear();
			}
			Enter(edge);
			if (FindMissingFact(block, Resolve) is { } fact)
			{
				return CheckResult.Rejected(ProofObligation.EntryFacts, $"{fact} on the way to block {block.Index}");
			}
			if (comparison.Difference is null && exit.Kind is IlExitKind.CutPoint && cutPoints.Find(block.Index, exit.Instruction) is { } cutPoint)
			{
				Arrival = cutPoint;
				return null;
			}
			if (!visited.Add(block.Index))
			{
				return CheckResult.Rejected(ProofObligation.SameBranches, $"the machine code comes back to block {block.Index}, the IL does not");
			}
		}
	}

	/// <summary>
	/// A value of the block that the walk has reached, in the terms of the block where it began.
	/// </summary>
	public Term Resolve(Term term)
	{
		Term value = values.Apply(term);
		return method.Variables.IsEmpty ? value : recorder.ReadVariablesEarly(value, variableLoads);
	}

	/// <summary>
	/// Notes where the exceptions of the current block go, and checks what the handler states on entry.
	/// </summary>
	/// <remarks>
	/// The block can only learn more until one of its effects throws, so what holds at its start is enough.
	/// </remarks>
	/// <returns>The first fact that does not hold, or null.</returns>
	private string? EnterProtection()
	{
		if (block.Handler is not { } edge || !block.CanThrow)
		{
			recorder.Way = null;
			return null;
		}
		LiftedBlock handler = method.Blocks[edge.Target];
		ImmutableArray<Term> arguments = [.. edge.Arguments.Select(Resolve)];
		recorder.Way = new MachineExceptionWay(edge.Target, arguments);
		Dictionary<Term, Term> parameters = [];
		for (int i = 0; i < arguments.Length; i++)
		{
			parameters.Add(handler.Parameters[i], arguments[i]);
		}
		return FindMissingFact(handler, t => terms.Substitute(t, parameters));
	}

	/// <summary>
	/// Records what the current block does, and notes what its results and its memory are here.
	/// </summary>
	/// <returns>Why the effects of the block make no sense, or null.</returns>
	private string? RepeatEffects()
	{
		// This one gives the block the numbers that the lifter gave it.
		EffectRecorder original = EffectRecorder.Start(terms, block);
		values.Set(original.Memory, recorder.Memory);
		foreach (Effect effect in block.Effects)
		{
			ImmutableArray<Term> arguments = [.. effect.Arguments.Select(Resolve)];
			Term? result = EffectRepetition.Repeat(original, effect, effect.Arguments);
			Term? here = isLeftOut(effect) ? null : EffectRepetition.Repeat(recorder, effect, arguments);
			if (result != effect.Result)
			{
				return $"{effect} has the result {result?.ToString() ?? "nothing"}";
			}
			if (result is not null && here is not null)
			{
				SetValue(result, here);
			}
			if (original.Memory.Kind is TermKind.Memory)
			{
				values.Set(original.Memory, recorder.Memory);
			}
		}
		return null;
	}

	/// <summary>
	/// Gives the parameters of the next block their values, all at the same moment.
	/// </summary>
	private void Enter(BlockEdge edge)
	{
		block = method.Blocks[edge.Target];
		TermSubstitution next = new(terms);
		for (int i = 0; i < block.Parameters.Length; i++)
		{
			next.Set(block.Parameters[i], Resolve(edge.Arguments[i]));
		}
		// The caller asks for values of the block before anything else happens there.
		next.Set(terms.Memory(block.Index, 0), recorder.Memory);
		values = next;
	}

	/// <summary>
	/// The first fact on entry to a block that does not hold here, or null.
	/// </summary>
	/// <param name="target">The block.</param>
	/// <param name="resolve">Turns the terms of the block into those that are used here.</param>
	private string? FindMissingFact(LiftedBlock target, Func<Term, Term> resolve)
	{
		foreach (Term fact in target.KnownNonNull)
		{
			Term reference = resolve(fact);
			if (fact != target.Exception && !recorder.KnownNonNull.Contains(reference) && !paths.Conditions.IsNotNull(reference))
			{
				return $"{reference} may be null";
			}
		}
		foreach (Term fact in target.KnownConditions)
		{
			Term condition = resolve(fact);
			if (!recorder.IsRefuted(terms.Not(condition)) && paths.Conditions.Apply(condition) != terms.True)
			{
				return $"{condition} may not hold";
			}
		}
		return target.InitializedClasses.FirstOrDefault(t => !recorder.InitializedClasses.Contains(t)) is { } type
			? $"{type} may not be initialized"
			: null;
	}

	/// <summary>
	/// The edge that the machine code takes, or null if it leaves the method. What the IL has not decided is decided both ways, one after
	/// the other.
	/// </summary>
	private BlockEdge? ChooseEdge()
	{
		BlockExit exit = block.Exit;
		switch (exit.Kind)
		{
			case BlockExitKind.Jump:
				return exit.Edges[0];
			case BlockExitKind.Branch:
				Term condition = Resolve(exit.Value!);
				// The other way would only be possible if a check had failed before, or a fact on entry did not hold.
				bool isTrue = hasHandlers && ValueRules.TryGetZeroTest(condition, out Term? tested, out bool isZeroIfTrue) && tested.IsReference && recorder.KnownNonNull.Contains(tested) ? !isZeroIfTrue : paths.Decide(condition);
				return exit.Edges[isTrue ? 0 : 1];
			case BlockExitKind.Switch:
				Term index = Resolve(exit.Value!);
				for (int i = 0; i < exit.Edges.Length - 1; i++)
				{
					if (paths.Decide(terms.Equal(index, terms.Constant((UInt128)i, index.Width))))
					{
						return exit.Edges[i];
					}
				}
				return exit.Edges[^1];
			default:
				return null;
		}
	}

	private void SetValue(Term original, Term value)
	{
		if (original.Kind is TermKind.ZeroExtend)
		{
			// The result of type bool is a single bit inside an extension, and conditions use the bit.
			original = original.Arguments[0];
			value = terms.Truncate(value, original.Width);
		}
		values.Set(original, value);
	}
}
