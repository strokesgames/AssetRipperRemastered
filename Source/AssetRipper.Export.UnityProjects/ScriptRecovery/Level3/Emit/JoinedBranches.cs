using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// Brings the two ways behind a test for null together if they do the same.
/// </summary>
/// <remarks>
/// <para>
/// IL2CPP writes a cast as a function that returns null for null. Native compilers put it into the method and copy what follows to both
/// ways: <c>field = (T)x</c> becomes "if the object is null, store null, otherwise check its type and store it". For null, the second
/// way does the same as the first one, because the check of a cast passes then. So the test is not in the source.
/// </para>
/// <para>
/// Nothing here has to be trusted: the body is compared with the original blocks.
/// </para>
/// </remarks>
internal sealed class JoinedBranches
{
	private readonly LiftedMethod original;
	private readonly TermFactory terms;
	private readonly LiftedBlock?[] blocks;
	private readonly Dictionary<Term, Term> names = [];
	private ImmutableArray<int> numbers = [];

	private JoinedBranches(LiftedMethod original)
	{
		this.original = original;
		terms = original.Terms;
		blocks = [.. original.Blocks];
	}

	/// <summary>
	/// Finds such tests in a method.
	/// </summary>
	/// <returns>The new method, or null if there is none.</returns>
	public static (LiftedMethod Method, JoinedBranches Origin)? TryRun(LiftedMethod method)
	{
		if (!method.Variables.IsEmpty || method.Blocks.Any(b => b.Handler is not null))
		{
			return null;
		}
		JoinedBranches joined = new(method);
		bool isChanged = false;
		for (int i = 0; i < joined.blocks.Length; i++)
		{
			while (joined.blocks[i] is { } block && joined.TryJoin(block))
			{
				isChanged = true;
			}
		}
		return isChanged ? (joined.CreateMethod(), joined) : null;
	}

	/// <summary>
	/// Makes a body say which of the original blocks its parts belong to.
	/// </summary>
	public GeneratedBody Restore(GeneratedBody body)
	{
		Witness witness = body.Witness;
		return body with { Witness = new Witness([.. witness.CutPoints.Select(Restore)], witness.Variables, witness.EmptyCalls, witness.InlinedCalls) };
	}

	private CutPoint Restore(CutPoint point)
	{
		return new CutPoint(numbers[point.Block], point.Instruction, [.. point.Locals.Select(l => l with { Value = terms.Substitute(l.Value, names) })]);
	}

	/// <summary>
	/// Joins the ways behind a block and then the block that follows if nothing else leads there.
	/// </summary>
	private bool TryJoin(LiftedBlock block)
	{
		if (block.Exit is not { Kind: BlockExitKind.Branch, Value: { } condition } || FindTested(condition, out bool isNullWhenTrue) is not { } reference)
		{
			return false;
		}
		(BlockEdge whenNull, BlockEdge whenSet) = isNullWhenTrue ? (block.Exit.Edges[0], block.Exit.Edges[1]) : (block.Exit.Edges[1], block.Exit.Edges[0]);
		if (Follow(block, whenNull, reference) is not { } a || Follow(block, whenSet, reference) is not { } b || !AreSame(a, b, reference))
		{
			return false;
		}
		// Without the first block, there can be a single way to a block that is still needed.
		int[] finished = [.. block.Exit.Edges.Select(e => e.Target).Where(IsOnlyWay)];
		foreach (int target in finished)
		{
			blocks[target] = null;
		}
		blocks[block.Index] = Replace(block, b.Effects, b.Exit);
		Extend(block.Index);
		return true;
	}

	/// <summary>
	/// The object that a condition compares with null, or null if it is something else.
	/// </summary>
	private static Term? FindTested(Term condition, out bool isNullWhenTrue)
	{
		isNullWhenTrue = condition.Kind is not TermKind.Not;
		Term positive = isNullWhenTrue ? condition : condition.Arguments[0];
		return positive is { Kind: TermKind.Equal, Arguments: [{ IsReference: true } reference, { IsZero: true }] } ? reference : null;
	}

	/// <summary>
	/// What happens from the start of a block to the end of the one that an edge leads to, or to the edge itself if there are other ways
	/// to that block.
	/// </summary>
	private (ImmutableArray<Effect> Effects, BlockExit Exit)? Follow(LiftedBlock block, BlockEdge edge, Term reference)
	{
		BlockReplay replay = Start(block);
		BlockExit exit = replay.Resolve(BlockExit.Jump(edge));
		if (!IsOnlyWay(edge.Target))
		{
			return (replay.Effects, exit);
		}
		LiftedBlock next = blocks[edge.Target]!;
		return replay.TryAppend(next, exit.Edges[0].Arguments, replay.Resolve(reference)) ? (replay.Effects, replay.Resolve(next.Exit)) : null;
	}

	private BlockReplay Start(LiftedBlock block)
	{
		BlockReplay replay = new(terms, block.Index, (block.KnownNonNull, block.InitializedClasses, block.KnownConditions), block.Handler is not null);
		replay.TryAppend(block, [.. block.Parameters], null);
		return replay;
	}

	/// <summary>
	/// Whether a single edge leads to a block.
	/// </summary>
	private bool IsOnlyWay(int target)
	{
		return target != 0 && blocks.Where(b => b is not null).SelectMany(b => b!.Exit.Edges).Count(e => e.Target == target) == 1;
	}

	/// <summary>
	/// Whether two ways do the same if an object is null.
	/// </summary>
	private bool AreSame((ImmutableArray<Effect> Effects, BlockExit Exit) a, (ImmutableArray<Effect> Effects, BlockExit Exit) b, Term reference)
	{
		Dictionary<Term, Term> isNull = [];
		isNull.Add(reference, terms.Null());
		return a.Exit.Kind == b.Exit.Kind
			&& Simplify(a.Exit.Value) == Simplify(b.Exit.Value)
			&& a.Exit.Edges.Select(e => e.Target).SequenceEqual(b.Exit.Edges.Select(e => e.Target))
			&& a.Exit.Edges.SelectMany(e => e.Arguments).Select(Simplify).SequenceEqual(b.Exit.Edges.SelectMany(e => e.Arguments).Select(Simplify))
			&& SimplifyEffects(a.Effects).SequenceEqual(SimplifyEffects(b.Effects), EffectEquality.Instance);

		Term? Simplify(Term? term)
		{
			return term is null ? null : terms.Substitute(term, isNull);
		}

		IEnumerable<Effect> SimplifyEffects(ImmutableArray<Effect> effects)
		{
			return effects.Select(e => new Effect(e.Kind, e.Origin, [.. e.Arguments.Select(t => Simplify(t)!)], e.Type, e.Method, e.Exception, e.Result, e.Evidence, frames: e.Frames))
				.Where(e => e.Kind is not EffectKind.ThrowIf || !e.Arguments[0].IsZero);
		}
	}

	/// <summary>
	/// Adds the next block to one that is the only way to it.
	/// </summary>
	private void Extend(int index)
	{
		while (blocks[index] is { Exit: { Kind: BlockExitKind.Jump, Edges: [BlockEdge edge] } } block && edge.Target != index && IsOnlyWay(edge.Target))
		{
			LiftedBlock next = blocks[edge.Target]!;
			BlockReplay replay = Start(block);
			replay.TryAppend(next, edge.Arguments, null);
			blocks[index] = Replace(block, replay.Effects, replay.Resolve(next.Exit));
			blocks[next.Index] = null;
		}
	}

	private static LiftedBlock Replace(LiftedBlock block, ImmutableArray<Effect> effects, BlockExit exit)
	{
		return new LiftedBlock(block.Index, block.Address, block.Parameters, block.KnownNonNull, block.InitializedClasses, effects, exit, block.KnownConditions);
	}

	/// <summary>
	/// Gives the remaining blocks numbers without gaps.
	/// </summary>
	private LiftedMethod CreateMethod()
	{
		numbers = [.. Enumerable.Range(0, blocks.Length).Where(i => blocks[i] is not null)];
		return new LiftedMethod(original.Method, terms, original.Variables, [.. numbers.Select((n, i) => Renumber(blocks[n]!, i))], original.Types);
	}

	private LiftedBlock Renumber(LiftedBlock block, int index)
	{
		ImmutableArray<Term> parameters = [.. block.Parameters.Select((p, i) => terms.Symbol(index, i, p.Width, p.Type))];
		Dictionary<Term, Term> start = [];
		start.Add(terms.Memory(block.Index, 0), terms.Memory(index, 0));
		foreach ((Term old, Term parameter) in block.Parameters.Zip(parameters))
		{
			start.Add(old, parameter);
			names.Add(parameter, old);
		}
		ImmutableArray<Term> nonNull = [.. block.KnownNonNull.Select(t => terms.Substitute(t, start))];
		ImmutableArray<Term> conditions = [.. block.KnownConditions.Select(t => terms.Substitute(t, start))];
		BlockReplay replay = new(terms, index, (nonNull, block.InitializedClasses, conditions), block.Handler is not null);
		replay.TryAppend(block, parameters, null);
		BlockExit exit = replay.Resolve(block.Exit);
		exit = BlockReplay.Create(exit.Kind, exit.Value, [.. exit.Edges.Select(e => e with { Target = numbers.IndexOf(e.Target) })]);
		return new LiftedBlock(index, block.Address, parameters, nonNull, block.InitializedClasses, replay.Effects, exit, conditions);
	}

	/// <summary>
	/// Compares effects by what they do and not by where they come from.
	/// </summary>
	private sealed class EffectEquality : IEqualityComparer<Effect>
	{
		public static EffectEquality Instance { get; } = new();

		public bool Equals(Effect? x, Effect? y)
		{
			return ReferenceEquals(x, y) || (x is not null && y is not null && x.IsSameAs(y));
		}

		public int GetHashCode(Effect obj)
		{
			return HashCode.Combine(obj.Kind, obj.Arguments.Length);
		}
	}
}
