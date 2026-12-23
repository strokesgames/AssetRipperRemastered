using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// What holds at each position of a block: which references are not null, which classes are initialized, and which loads would still
/// read the value they stand for.
/// </summary>
/// <remarks>
/// Position <c>n</c> is the moment before effect <c>n</c>. The position behind the last effect is the end of the block, and one more
/// stands for the ways out of it, where nothing has changed since. Everything is worked out by repeating the effects on an <see cref="EffectRecorder"/>, because a load can only be written where the evaluator of the IL would
/// get the same term for it.
/// </remarks>
internal sealed class BlockTimeline
{
	private readonly LiftedBlock block;
	private readonly EffectRecorder recorder;
	private readonly List<Term> memories = [];
	private readonly Dictionary<Term, int> nonNull = [];
	private readonly Dictionary<ManagedType, int> initialized = [];
	private readonly Dictionary<Term, int> refuted = [];
	private readonly HashSet<(Term, ManagedType)> tests = [];
	private readonly Dictionary<Term, int> results = [];
	private readonly Dictionary<Term, List<(int Start, int End)>> lifetimes = [];
	private readonly Dictionary<Term, int> deadlines = [];

	/// <summary>
	/// The factory of the method.
	/// </summary>
	public TermFactory Terms { get; }

	/// <summary>
	/// The effects of the block.
	/// </summary>
	public ImmutableArray<Effect> Effects => block.Effects;

	/// <summary>
	/// The position at the end of the block.
	/// </summary>
	public int End => block.Effects.Length;

	/// <summary>
	/// Repeats the effects of a block.
	/// </summary>
	/// <param name="terms">The factory of the method.</param>
	/// <param name="block">The block.</param>
	/// <param name="loads">The loads whose lifetimes are wanted.</param>
	public BlockTimeline(TermFactory terms, LiftedBlock block, IEnumerable<Term> loads)
	{
		Terms = terms;
		this.block = block;
		foreach (Term reference in block.KnownNonNull)
		{
			nonNull.TryAdd(reference, 0);
		}
		foreach (Term condition in block.KnownConditions)
		{
			refuted.TryAdd(Terms.Not(condition), 0);
		}
		foreach (ManagedType type in block.InitializedClasses)
		{
			initialized.TryAdd(type, 0);
		}
		Term[] variables = [.. loads.Where(l => VariableUse.FindVariable(l.Arguments[1]) is not null)];
		ILookup<Term, Term> loadsByEpoch = loads.Except(variables).ToLookup(l => GetEpoch(l.Arguments[0]));
		recorder = new EffectRecorder(Terms, block.Index, block.KnownNonNull, block.InitializedClasses, block.KnownConditions);
		Term? lastMemory = null;
		for (int position = 0; position <= End + 1; position++)
		{
			memories.Add(recorder.Memory);
			bool isMemoryChanged = recorder.Memory != lastMemory;
			lastMemory = recorder.Memory;
			// The variables of the frame keep their values longer than an epoch.
			foreach (Term load in loadsByEpoch[GetEpoch(lastMemory)].Concat(variables))
			{
				List<(int Start, int End)> lifetime = GetLifetime(load);
				bool wasAlive = lifetime.Count > 0 && lifetime[^1].End == position;
				bool isAlive = isMemoryChanged
					? TermLeaves.Unwrap(recorder.Load(load.Arguments[1], (ManagedType)load.Tag!)) == load
					: wasAlive;
				if (isAlive && wasAlive)
				{
					lifetime[^1] = (lifetime[^1].Start, position + 1);
				}
				else if (isAlive)
				{
					lifetime.Add((position, position + 1));
				}
			}
			if (position < End)
			{
				Effect effect = Effects[position];
				Repeat(recorder, effect);
				if (effect.Result is { } result)
				{
					results.Add(TermLeaves.Unwrap(result), position);
				}
				Term? reference = effect.Kind is EffectKind.NullCheck ? effect.Arguments[0] : effect.Result;
				if (reference is not null && recorder.KnownNonNull.Contains(reference))
				{
					nonNull.TryAdd(reference, position + 1);
				}
				if (effect.Kind is EffectKind.ThrowIf)
				{
					refuted.TryAdd(effect.Arguments[0], position + 1);
				}
				if (effect.Kind is EffectKind.NullCheck && ConditionFacts.FindTested(effect.Arguments[0]) is { } tested)
				{
					nonNull.TryAdd(tested, position + 1);
					refuted.TryAdd(Terms.Not(effect.Arguments[0].Arguments[0]), position + 1);
					tests.Add((tested, (ManagedType)effect.Arguments[0].Arguments[0].Tag!));
				}
				if (effect.Type is not null && recorder.InitializedClasses.Contains(effect.Type))
				{
					initialized.TryAdd(effect.Type, position + 1);
				}
			}
		}
	}

	/// <summary>
	/// Whether a reference is certainly not null at a position.
	/// </summary>
	public bool IsNonNull(Term reference, int position)
	{
		return reference.Kind is TermKind.StringLiteral || (nonNull.TryGetValue(reference, out int since) && since <= position);
	}

	/// <summary>
	/// Whether a condition certainly does not hold at a position.
	/// </summary>
	public bool IsRefuted(Term condition, int position)
	{
		return ConditionFacts.IsRefuted(refuted.Where(p => p.Value <= position).Select(p => p.Key), r => IsNonNull(r, position), condition);
	}

	/// <summary>
	/// The position from which the static constructor of a class has run, or null if the block never says so.
	/// </summary>
	public int? GetInitialization(ManagedType type)
	{
		return initialized.TryGetValue(type, out int since) ? since : null;
	}

	/// <summary>
	/// The value that reading a location at a position gives.
	/// </summary>
	public Term Read(Term address, ManagedType type, int position)
	{
		return recorder.Load(memories[position], address, type);
	}

	/// <summary>
	/// Whether reading the location of a load at a position gives its value.
	/// </summary>
	public bool IsAlive(Term load, int position)
	{
		return lifetimes.TryGetValue(load, out List<(int Start, int End)>? lifetime)
			? lifetime.Exists(l => l.Start <= position && position < l.End)
			: TermLeaves.Unwrap(Read(load.Arguments[1], (ManagedType)load.Tag!, position)) == load;
	}

	/// <summary>
	/// Whether reading the location of a load gives its value at one of some positions.
	/// </summary>
	public bool IsAliveBetween(Term load, int first, int last)
	{
		return GetLifetime(load).Exists(l => l.Start <= last && first < l.End);
	}

	/// <summary>
	/// The number of the effect that yields a result.
	/// </summary>
	public int GetEffect(Term result)
	{
		return results[result];
	}

	/// <summary>
	/// When a value has to be computed: twice the position of the last moment at which it can still be read, or of the first effect
	/// that computing it causes and one more. It is <see cref="int.MaxValue"/> if any moment will do, and -1 for a variable.
	/// </summary>
	/// <remarks>
	/// Operands whose order does not matter to the result are computed in the order of these numbers, which is that of the source.
	/// </remarks>
	public int GetDeadline(Term term)
	{
		if (!deadlines.TryGetValue(term, out int deadline))
		{
			deadline = term.Kind switch
			{
				// A variable comes first where nothing decides, as in "sum += Next()" and "i < Count()".
				TermKind.Symbol => -1,
				TermKind.Result => (2 * GetEffect(term)) + 1,
				TermKind.ArrayLength => GetChecks(term) is [int check, ..] ? (2 * check) + 1 : int.MaxValue,
				TermKind.Load => int.Min(GetChecks(term) is [int check, ..] ? (2 * check) + 1 : int.MaxValue, GetLifetime(term) is [.., (int _, int end)] && end <= End ? 2 * (end - 1) : int.MaxValue),
				_ => int.MaxValue,
			};
			foreach (Term operand in TermLeaves.GetOperands(term))
			{
				deadline = int.Min(deadline, GetDeadline(operand));
			}
			deadlines.Add(term, deadline);
		}
		return deadline;
	}

	/// <summary>
	/// The numbers of the effects that come with a load or the length of an array, in order: a null check and the check of the index or
	/// of the type of a box, or a class initialization.
	/// </summary>
	public ImmutableArray<int> GetChecks(Term load)
	{
		int since = TermLeaves.GetObject(load) is { } reference
			? nonNull.GetValueOrDefault(reference)
			: TermLeaves.GetStaticOwner(load) is { } type ? initialized.GetValueOrDefault(type) : 0;
		int guardedSince = TermLeaves.GetRoot(load) switch
		{
			{ Kind: TermKind.ElementAddress } element => refuted.GetValueOrDefault(Terms.IsOutOfRange(element.Arguments[0], element.Arguments[1])),
			{ Kind: TermKind.BoxedValueAddress, Tag: ManagedType boxed } value => refuted.GetValueOrDefault(Terms.Not(Terms.IsBoxed(value.Arguments[0], boxed))),
			_ => 0,
		};
		ImmutableArray<int>.Builder checks = ImmutableArray.CreateBuilder<int>();
		if (since > 0 && Effects[since - 1].Kind is EffectKind.NullCheck or EffectKind.ClassInitialization)
		{
			checks.Add(since - 1);
		}
		if (guardedSince > 0)
		{
			checks.Add(guardedSince - 1);
		}
		return checks.ToImmutable();
	}

	/// <summary>
	/// The types that the block casts an object to, in the order of the checks.
	/// </summary>
	public IEnumerable<ManagedType> GetCasts(Term reference)
	{
		return refuted.OrderBy(p => p.Value).ThenBy(p => p.Key.Id).Select(p => ConditionFacts.FindCast(p.Key, reference)).OfType<ManagedType>();
	}

	/// <summary>
	/// Whether the block does not cast an object to a type but tests it, and throws a <see cref="NullReferenceException"/> if that fails.
	/// </summary>
	public bool IsTested(Term reference, ManagedType type)
	{
		return tests.Contains((reference, type));
	}

	/// <summary>
	/// The positions at which a load gives its value, as ranges without their ends. A store can end one, and storing the same value
	/// again starts the next one.
	/// </summary>
	private List<(int Start, int End)> GetLifetime(Term load)
	{
		if (!lifetimes.TryGetValue(load, out List<(int Start, int End)>? lifetime))
		{
			lifetime = [];
			lifetimes.Add(load, lifetime);
		}
		return lifetime;
	}

	private static void Repeat(EffectRecorder recorder, Effect effect)
	{
		switch (effect.Kind)
		{
			case EffectKind.Store:
				recorder.Store(effect.Origin, effect.Arguments[0], effect.Type!, effect.Arguments[1]);
				break;
			case EffectKind.Call:
				recorder.Call(effect.Origin, effect.Method!, effect.Arguments, effect.Evidence, neverThrows: effect.NeverThrows);
				break;
			case EffectKind.VirtualCall:
				recorder.VirtualCall(effect.Origin, effect.Method!, effect.Arguments);
				break;
			case EffectKind.LambdaCache:
				recorder.CacheLambda(effect.Origin, effect.Type!, effect.Arguments[0], effect.Arguments[1], effect.Arguments[2]);
				break;
			case EffectKind.ClassInitialization:
				recorder.InitializeClass(effect.Origin, effect.Type!);
				break;
			case EffectKind.NullCheck:
				recorder.CheckNotNull(effect.Origin, effect.Arguments[0]);
				break;
			case EffectKind.ThrowIf:
				recorder.ThrowIf(effect.Origin, effect.Arguments[0], effect.Exception);
				break;
			case EffectKind.Allocate:
				recorder.Allocate(effect.Origin, effect.Type!);
				break;
			case EffectKind.AllocateArray:
				recorder.AllocateArray(effect.Origin, effect.Result!.Type!, effect.Arguments[0]);
				break;
			case EffectKind.Box:
				recorder.Box(effect.Origin, effect.Type!, effect.Arguments[0], effect.Result!.Type!);
				break;
			default:
				throw new StubException(StubReason.NotExpressible, effect.Kind.ToString());
		}
	}

	/// <summary>
	/// The memory at the start of the epoch that a memory belongs to.
	/// </summary>
	public static Term GetEpoch(Term memory)
	{
		while (memory.Kind is TermKind.MemoryUpdate)
		{
			memory = memory.Arguments[0];
		}
		return memory;
	}
}
