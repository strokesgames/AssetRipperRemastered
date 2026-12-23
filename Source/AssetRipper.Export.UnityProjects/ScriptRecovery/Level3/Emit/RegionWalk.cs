using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// Follows a method on one path for as long as it does what a callee does there.
/// </summary>
/// <remarks>
/// All values are in the terms of the block where the code of the callee begins, as in <see cref="MachineWalk"/>.
/// </remarks>
internal sealed class RegionWalk
{
	private readonly BlockReads reads;
	private readonly TermFactory terms;
	private readonly PathConditions conditions;
	private readonly int start;
	private readonly bool hasVariables;
	private readonly EffectRecorder recorder;
	private EffectRecorder original;
	private readonly HashSet<int> passed;
	private readonly List<RegionWalk> stops = [];
	private readonly Dictionary<Term, Term> variableLoads = [];
	private TermSubstitution values;

	/// <summary>
	/// The block in which the walk is.
	/// </summary>
	public LiftedBlock Block { get; private set; }

	/// <summary>
	/// The number of effects of the block that the walk has done.
	/// </summary>
	public int Effect { get; private set; }

	/// <summary>
	/// The number of blocks that the walk has entered.
	/// </summary>
	public int BlockCount { get; private set; }

	/// <summary>
	/// Every place where the walk could have ended, the last one first. It was at each of them after the callee had done everything, but
	/// the path knew how to go on.
	/// </summary>
	public IEnumerable<RegionWalk> Stops => Enumerable.Reverse(stops).Prepend(this);

	/// <param name="method">The method.</param>
	/// <param name="reads">Notes the blocks through which the walk goes.</param>
	/// <param name="start">The number of the block where the walk begins.</param>
	/// <param name="conditions">What is known on the path.</param>
	public RegionWalk(LiftedMethod method, BlockReads reads, int start, PathConditions conditions)
	{
		passed = [];
		this.reads = reads;
		this.start = start;
		hasVariables = !method.Variables.IsEmpty;
		this.conditions = conditions;
		terms = method.Terms;
		values = new TermSubstitution(terms);
		Block = reads.Get(start);
		recorder = CreateRecorder(Block);
		original = CreateRecorder(Block);
	}

	/// <summary>
	/// Remembers where another walk is.
	/// </summary>
	private RegionWalk(RegionWalk other)
	{
		reads = other.reads;
		hasVariables = other.hasVariables;
		terms = other.terms;
		conditions = other.conditions;
		recorder = other.recorder;
		original = other.original;
		passed = [.. other.passed];
		values = other.values.Clone();
		Block = other.Block;
		Effect = other.Effect;
		BlockCount = other.BlockCount;
	}

	/// <summary>
	/// Goes on until everything has happened that the callee does, and then as far as the path decides the way.
	/// </summary>
	/// <param name="effects">What the method has done before the callee, and what the callee does, without what does nothing on the
	/// path: see <see cref="DoesNothing"/>.</param>
	/// <returns>False if the method does something else.</returns>
	public bool Follow(IReadOnlyList<Effect> effects)
	{
		HashSet<int> visited = [];
		int matched = 0;
		while (true)
		{
			while (Effect < Block.Effects.Length)
			{
				Effect effect = Block.Effects[Effect];
				int count = recorder.Effects.Count;
				if (matched == effects.Count && !IsKnown(effect))
				{
					return true;
				}
				Repeat(effect);
				if (recorder.Effects.Count > count && !DoesNothing(conditions, recorder.Effects[count]))
				{
					if (matched == effects.Count || !recorder.Effects[count].IsSameAs(effects[matched]) || (effect.CanThrow && !HasSameHandler()))
					{
						return false;
					}
					matched++;
				}
				visited.Clear();
			}
			if (FindEdge() is not { } edge)
			{
				return matched == effects.Count;
			}
			if (!visited.Add(Block.Index))
			{
				return false;
			}
			Enter(edge);
			if (matched == effects.Count)
			{
				stops.Add(new RegionWalk(this));
			}
		}
	}

	/// <summary>
	/// Whether an effect is the check of a reference that is not null on a path.
	/// </summary>
	public static bool DoesNothing(PathConditions conditions, Effect effect)
	{
		return effect.Kind is EffectKind.NullCheck && conditions.IsNotNull(effect.Arguments[0]);
	}

	/// <summary>
	/// A value of the block in the terms of the block where the walk began. What is in a variable is read as early as possible, because the
	/// callee does the same.
	/// </summary>
	public Term Substitute(Term term)
	{
		Term value = values.Apply(term);
		return hasVariables ? recorder.ReadVariablesEarly(value, variableLoads) : value;
	}

	/// <summary>
	/// The same value, simplified with everything that is known on the path.
	/// </summary>
	public Term Resolve(Term term)
	{
		return conditions.Apply(Substitute(term));
	}

	/// <summary>
	/// Whether a value from the block where the walk began is null on the path.
	/// </summary>
	public bool IsNull(Term value)
	{
		return conditions.Apply(terms.IsZero(value)) is { IsConstant: true, IsZero: false };
	}

	/// <summary>
	/// The reference that the next effect checks for null, in the terms of the block where the walk began. Null if it does something else.
	/// </summary>
	public Term? FindCheckedReference()
	{
		return Effect < Block.Effects.Length && Block.Effects[Effect] is { Kind: EffectKind.NullCheck } check ? Substitute(check.Arguments[0]) : null;
	}

	/// <summary>
	/// Whether the walk has gone past a place.
	/// </summary>
	public bool HasPassed(HiddenMember place)
	{
		return passed.Contains(place.Block) || (Block.Index == place.Block && Effect > place.Effect);
	}

	/// <summary>
	/// Whether an effect does nothing on this path, because the path has already checked the same.
	/// </summary>
	/// <remarks>
	/// If the object is in a variable that a new block reads again, the check belongs to the next statement: <c>if (x != null) { x.Run(); }</c>.
	/// </remarks>
	private bool IsKnown(Effect effect)
	{
		return effect.Kind switch
		{
			EffectKind.NullCheck => recorder.KnownNonNull.Contains(values.Apply(effect.Arguments[0])) || conditions.IsNotNull(values.Apply(effect.Arguments[0])),
			EffectKind.ClassInitialization => recorder.InitializedClasses.Contains(effect.Type!),
			_ => false,
		};
	}

	/// <summary>
	/// Whether an exception goes from the block to where it would go if the walk were still in its first block. A call throws all of its
	/// exceptions in one place.
	/// </summary>
	private bool HasSameHandler()
	{
		BlockEdge? first = reads.Get(start).Handler;
		return Block.Index == start || (first is null ? Block.Handler is null
			: Block.Handler is { } handler && handler.Target == first.Target && handler.Arguments.Select(Substitute).SequenceEqual(first.Arguments));
	}

	private void Repeat(Effect effect)
	{
		ImmutableArray<Term> arguments = [.. effect.Arguments.Select(Substitute)];
		Term? result = EffectRepetition.Repeat(original, effect, effect.Arguments);
		Term? here = EffectRepetition.Repeat(recorder, effect, arguments);
		if (result is not null && here is not null)
		{
			values.Set(TermLeaves.Unwrap(result), TermLeaves.Unwrap(here));
		}
		if (original.Memory.Kind is TermKind.Memory)
		{
			values.Set(original.Memory, recorder.Memory);
		}
		Effect++;
	}

	/// <summary>
	/// The way out of the block if there is only one on this path, or null.
	/// </summary>
	private BlockEdge? FindEdge()
	{
		BlockExit exit = Block.Exit;
		switch (exit.Kind)
		{
			case BlockExitKind.Jump:
				return exit.Edges[0];
			case BlockExitKind.Branch:
				Term condition = Resolve(exit.Value!);
				return condition.IsConstant ? exit.Edges[condition.IsZero ? 1 : 0] : null;
			case BlockExitKind.Switch:
				Term index = Resolve(exit.Value!);
				return !index.IsConstant ? null : index.Value < (UInt128)(exit.Edges.Length - 1) ? exit.Edges[(int)index.Value] : exit.Edges[^1];
			default:
				return null;
		}
	}

	private void Enter(BlockEdge edge)
	{
		passed.Add(Block.Index);
		LiftedBlock next = reads.Get(edge.Target);
		TermSubstitution parameters = new(terms);
		for (int i = 0; i < next.Parameters.Length; i++)
		{
			parameters.Set(next.Parameters[i], values.Apply(edge.Arguments[i]));
		}
		Block = next;
		original = CreateRecorder(next);
		parameters.Set(original.Memory, recorder.Memory);
		values = parameters;
		Effect = 0;
		BlockCount++;
	}

	private EffectRecorder CreateRecorder(LiftedBlock block)
	{
		return EffectRecorder.Start(terms, block);
	}
}
