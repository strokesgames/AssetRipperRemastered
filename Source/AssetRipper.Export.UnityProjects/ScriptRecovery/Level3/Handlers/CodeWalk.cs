using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Handlers;

/// <summary>
/// Follows the blocks of a method from an effect to the next one, as if there were no borders between the blocks.
/// </summary>
/// <remarks>
/// Results and memories get the numbers of a block of their own. Two walks that do the same therefore have the same terms.
/// </remarks>
internal sealed class CodeWalk
{
	private readonly IReadOnlyList<LiftedBlock> blocks;
	private readonly TermFactory terms;
	private readonly EffectRecorder recorder;
	private readonly HashSet<Term> nonNull = [];
	private EffectRecorder original;
	private Dictionary<Term, Term> values;

	/// <summary>
	/// The block that the walk has reached.
	/// </summary>
	public LiftedBlock Block { get; private set; }

	/// <summary>
	/// The number of effects of the block that are behind it.
	/// </summary>
	public int Position { get; private set; }

	/// <param name="blocks">The blocks of the method.</param>
	/// <param name="terms">The factory of the method.</param>
	/// <param name="number">The number of a block that does not exist, for the results of the walk.</param>
	/// <param name="start">The number of the block where the walk begins.</param>
	/// <param name="arguments">The values of its parameters.</param>
	public CodeWalk(IReadOnlyList<LiftedBlock> blocks, TermFactory terms, int number, int start, IEnumerable<Term> arguments)
	{
		this.blocks = blocks;
		this.terms = terms;
		recorder = new EffectRecorder(terms, number, [], []);
		Block = blocks[start];
		values = Enter([.. arguments]);
		original = CreateOriginal();
	}

	/// <summary>
	/// A value of the block, in terms of the walk.
	/// </summary>
	public Term Resolve(Term term)
	{
		return terms.Substitute(term, values);
	}

	/// <summary>
	/// Whether the blocks so far say that a reference is not null.
	/// </summary>
	public bool IsNotNull(Term reference)
	{
		return nonNull.Contains(reference);
	}

	/// <summary>
	/// Adds a reference that is not null.
	/// </summary>
	public void AssumeNotNull(Term reference)
	{
		nonNull.Add(reference);
	}

	/// <summary>
	/// The next effect with its operands, or null if the block has come to its end.
	/// </summary>
	public (Effect Effect, ImmutableArray<Term> Arguments)? GetNext()
	{
		return Position < Block.Effects.Length ? (Block.Effects[Position], [.. Block.Effects[Position].Arguments.Select(Resolve)]) : null;
	}

	/// <summary>
	/// Goes past the next effect.
	/// </summary>
	public void Accept()
	{
		Effect effect = Block.Effects[Position++];
		ImmutableArray<Term> arguments = [.. effect.Arguments.Select(Resolve)];
		Term? result = EffectRepetition.Repeat(original, effect, effect.Arguments);
		Term? here = EffectRepetition.Repeat(recorder, effect, arguments);
		if (effect.Kind is EffectKind.NullCheck)
		{
			nonNull.Add(arguments[0]);
		}
		if (result is not null && here is not null)
		{
			// The result of type bool is a single bit inside an extension, and conditions use the bit.
			bool isBit = result.Kind is TermKind.ZeroExtend;
			Term key = isBit ? result.Arguments[0] : result;
			values[key] = isBit ? terms.Truncate(here, key.Width) : here;
		}
		if (original.Memory.Kind is TermKind.Memory)
		{
			values[original.Memory] = recorder.Memory;
		}
	}

	/// <summary>
	/// Goes past effects without a result that belong to something else. What the walk does behind them starts from the memory that they
	/// leave.
	/// </summary>
	public void Skip(int count)
	{
		for (int i = 0; i < count; i++)
		{
			Effect effect = Block.Effects[Position++];
			EffectRepetition.Repeat(original, effect, effect.Arguments);
		}
		values[original.Memory] = recorder.Memory;
	}

	/// <summary>
	/// Goes to the next block.
	/// </summary>
	/// <param name="edge">The way out of the current one, which must be at its end.</param>
	public void Follow(BlockEdge edge)
	{
		ImmutableArray<Term> arguments = [.. edge.Arguments.Select(Resolve)];
		Block = blocks[edge.Target];
		Position = 0;
		values = Enter(arguments);
		original = CreateOriginal();
	}

	private Dictionary<Term, Term> Enter(ImmutableArray<Term> arguments)
	{
		Dictionary<Term, Term> result = [];
		result.Add(terms.Memory(Block.Index, 0), recorder.Memory);
		for (int i = 0; i < arguments.Length; i++)
		{
			result.Add(Block.Parameters[i], arguments[i]);
		}
		nonNull.UnionWith(Block.KnownNonNull.Select(t => terms.Substitute(t, result)));
		return result;
	}

	private EffectRecorder CreateOriginal()
	{
		return new EffectRecorder(terms, Block.Index, Block.KnownNonNull, Block.InitializedClasses, Block.KnownConditions);
	}
}
