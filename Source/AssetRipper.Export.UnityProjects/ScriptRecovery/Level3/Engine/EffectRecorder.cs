using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

/// <summary>
/// Keeps the memory and the list of effects while an evaluator walks through one block.
/// </summary>
/// <remarks>
/// <para>
/// The machine code evaluator and the IL evaluator both use this class, so results and memory epochs get the same numbers on both
/// sides exactly when both sides do the same things in the same order. An evaluator never creates a
/// <see cref="TermKind.Result"/>, <see cref="TermKind.Memory"/> or <see cref="Effect"/> itself.
/// </para>
/// <para>
/// Memory is divided into epochs. A call, a class initialization or a memory barrier can change any location, so it starts a new
/// epoch and every later load is a different value. Within an epoch, <see cref="TermFactory.Load"/> decides which stores a load sees.
/// Allocating memory, a null check and a conditional throw change nothing.
/// </para>
/// <para>
/// Creating an object also runs the static constructor of its class, because the allocation function of the runtime does that itself.
/// It can change any location too, so it starts a new epoch unless the class is known to be initialized.
/// </para>
/// <para>
/// The variables of the frame are an exception: only a call that gets the address of one can change it, because a by-reference cannot be
/// kept anywhere after a call. So their values live on in the next epoch.
/// </para>
/// <para>
/// For the same reason, no static constructor can tell whether a variable gets its value before or after it. Machine code often
/// initializes the class of a method first and then fills the variables whose addresses the method gets, while the call itself
/// initializes the class in IL. So such a store always comes before the class initializations that it directly follows, unless its value
/// was read after them. Only a handler can tell the difference if the static constructor throws, so the order stays as it is if one of
/// them leads to a handler.
/// </para>
/// <para>
/// A null check, class initialization or conditional throw that the block already made, or that a fact on entry makes unnecessary, is
/// left out. One side may therefore have more of them than the other without a difference.
/// </para>
/// <para>
/// IL stores a structure at once, while a compiler copies it in any order and mixes that with other stores. Nobody can see the order of
/// stores to different places that directly follow each other, so the stores to one structure are brought together: see
/// <see cref="StoreOrder"/>.
/// </para>
/// </remarks>
internal sealed class EffectRecorder
{
	/// <summary>
	/// The number of the block that the results seem to come from which are counted apart. No method has that many blocks.
	/// </summary>
	public const int ApartBlock = 0x40000000;

	private readonly TermFactory terms;
	private readonly int block;
	private readonly List<Effect> effects = [];
	private readonly HashSet<Term> nonNull;
	private readonly HashSet<ManagedType> initialized;
	private readonly HashSet<Term> refuted = [];
	private Dictionary<Term, List<Term>>? typeTests;
	private Term memory;
	private Term memoryBeforeStores;
	private int firstStore;
	private int countedApart;
	private readonly List<(Term End, VariableUse Use)> epochs = [];

	/// <summary>
	/// The results so far. That of a <see cref="bool"/> is the single bit without its extension.
	/// </summary>
	private readonly List<Term> results = [];

	/// <summary>
	/// The effects so far, in order.
	/// </summary>
	public IReadOnlyList<Effect> Effects => effects;

	/// <summary>
	/// The memory at this point, in which <see cref="Load"/> reads.
	/// </summary>
	public Term Memory => memory;

	/// <summary>
	/// The references that are not null at this point, because the block checked or created them or because of a fact on entry.
	/// They have no order.
	/// </summary>
	public IReadOnlySet<Term> KnownNonNull => nonNull;

	/// <summary>
	/// The classes whose static constructor has run at this point. They have no order.
	/// </summary>
	public IReadOnlySet<ManagedType> InitializedClasses => initialized;

	/// <summary>
	/// The conditions that certainly do not hold at this point, because the block would have thrown an exception or because of a fact on
	/// entry. They have no order.
	/// </summary>
	public IReadOnlySet<Term> RefutedConditions => refuted;

	/// <summary>
	/// What happens from now on if an effect throws. Whoever evaluates a method with handlers keeps it up to date.
	/// </summary>
	public ExceptionWay? Way { get; set; }

	/// <summary>
	/// Whether the exceptions of the whole block go to a handler. Whoever knows the way of each single effect says it with <see cref="Way"/>
	/// instead.
	/// </summary>
	public bool HasHandler { get; set; }

	/// <summary>
	/// Whether a new object is counted apart from the other results, or null if none is. If two compilers made code from the same source, one
	/// of them can have an object that the other one does without, and that must not change the numbers of everything behind it.
	/// </summary>
	public Func<EffectKind, ManagedType, bool>? IsCountedApart { get; init; }

	/// <summary>
	/// Whether no other method can change what is at an address, or null if only the variables of the frame are like that.
	/// </summary>
	public Func<Term, bool>? IsPrivate { get; init; }

	/// <summary>
	/// Starts a block.
	/// </summary>
	/// <param name="terms">The factory of the method.</param>
	/// <param name="block">The number of the block.</param>
	/// <param name="knownNonNull">The references that are not null on entry, from <see cref="LiftedBlock.KnownNonNull"/>.</param>
	/// <param name="initializedClasses">The classes that are initialized on entry, from <see cref="LiftedBlock.InitializedClasses"/>.</param>
	/// <param name="knownConditions">The conditions that hold on entry, from <see cref="LiftedBlock.KnownConditions"/>.</param>
	public EffectRecorder(TermFactory terms, int block, IEnumerable<Term> knownNonNull, IEnumerable<ManagedType> initializedClasses, IEnumerable<Term>? knownConditions = null)
	{
		this.terms = terms;
		this.block = block;
		nonNull = [.. knownNonNull];
		initialized = [.. initializedClasses];
		foreach (Term condition in knownConditions ?? [])
		{
			Refute(terms.Not(condition));
		}
		memory = terms.Memory(block, 0);
		memoryBeforeStores = memory;
	}

	private EffectRecorder(EffectRecorder other)
	{
		terms = other.terms;
		block = other.block;
		effects = [.. other.effects];
		nonNull = [.. other.nonNull];
		initialized = [.. other.initialized];
		refuted = [.. other.refuted];
		typeTests = other.typeTests?.ToDictionary(p => p.Key, p => new List<Term>(p.Value));
		memory = other.memory;
		memoryBeforeStores = other.memoryBeforeStores;
		firstStore = other.firstStore;
		epochs = [.. other.epochs];
		results = [.. other.results];
		Way = other.Way;
		HasHandler = other.HasHandler;
		IsCountedApart = other.IsCountedApart;
		IsPrivate = other.IsPrivate;
		countedApart = other.countedApart;
	}

	/// <summary>
	/// Makes a recorder that goes on from this point by itself.
	/// </summary>
	public EffectRecorder Clone()
	{
		return new EffectRecorder(this);
	}

	/// <summary>
	/// Whether an effect so far has yielded a result.
	/// </summary>
	/// <param name="result">The result, without the extension of a <see cref="bool"/>.</param>
	public bool HasResult(Term result)
	{
		int ordinal = (int)(result.Value & uint.MaxValue);
		return ordinal < results.Count && results[ordinal] == result;
	}

	/// <summary>
	/// Starts a block that is there already, for example to repeat what it does.
	/// </summary>
	public static EffectRecorder Start(TermFactory terms, LiftedBlock block)
	{
		EffectRecorder recorder = new(terms, block.Index, block.KnownNonNull, block.InitializedClasses, block.KnownConditions);
		recorder.HasHandler = block.Handler is not null;
		return recorder;
	}

	/// <summary>
	/// The value at an address at this point.
	/// </summary>
	/// <param name="address">The address of a leaf.</param>
	/// <param name="type">The type of the location, which is never a structure.</param>
	public Term Load(Term address, ManagedType type)
	{
		return Load(memory, address, type);
	}

	/// <summary>
	/// The value at an address at an earlier point.
	/// </summary>
	/// <param name="memory">What <see cref="Memory"/> was.</param>
	/// <param name="address">The address of a leaf.</param>
	/// <param name="type">The type of the location, which is never a structure.</param>
	public Term Load(Term memory, Term address, ManagedType type)
	{
		Term value = terms.Load(memory, address, type);
		if (VariableUse.FindVariable(address) is { } variable)
		{
			for (int i = CountEpochsBefore(memory) - 1; i >= 0 && IsFromStart(value, address) && !epochs[i].Use.CanChange(variable); i--)
			{
				value = terms.Load(epochs[i].End, address, type);
			}
		}
		else if (IsPrivate is not null && IsPrivate.Invoke(address))
		{
			for (int i = CountEpochsBefore(memory) - 1; i >= 0 && IsFromStart(value, address); i--)
			{
				value = terms.Load(epochs[i].End, address, type);
			}
		}
		return value;
	}

	/// <summary>
	/// The same value, in which each load from a variable of the frame names the first memory that has this content. Two blocks that are
	/// followed one after the other do not know that no effect between them can have changed the variable.
	/// </summary>
	/// <param name="value">A value in the terms of the recorder.</param>
	/// <param name="known">The loads that were looked at before.</param>
	public Term ReadVariablesEarly(Term value, Dictionary<Term, Term> known)
	{
		if (!value.Contains(TermContents.Load))
		{
			return value;
		}
		Dictionary<Term, Term> changed = [];
		HashSet<Term> visited = [];
		Visit(value);
		return changed.Count == 0 ? value : terms.Substitute(value, changed);

		void Visit(Term term)
		{
			if (!term.Contains(TermContents.Load) || !visited.Add(term))
			{
				return;
			}
			if (term.Kind is TermKind.Load && VariableUse.FindVariable(term.Arguments[1]) is not null)
			{
				if (!known.TryGetValue(term, out Term? early))
				{
					early = terms.Truncate(Load(term.Arguments[0], term.Arguments[1], (ManagedType)term.Tag!), term.Width);
					known.Add(term, early);
				}
				if (early != term)
				{
					changed.Add(term, early);
				}
				return;
			}
			foreach (Term argument in term.Arguments)
			{
				Visit(argument);
			}
		}
	}

	/// <summary>
	/// Stores a value. It can become a part of the store to a structure that has already begun, or do nothing if the structure already
	/// got the same value there. Nobody else sees a variable of the frame, so giving it the value that it has is nothing at all.
	/// </summary>
	/// <param name="origin">The address or index of the instruction.</param>
	/// <param name="address">The address of a leaf.</param>
	/// <param name="type">The type of the location, which is never a structure.</param>
	/// <param name="value">The value, with the width of the type.</param>
	public void Store(long origin, Term address, ManagedType type, Term value)
	{
		if (VariableUse.FindVariable(address) is not null)
		{
			if (Load(address, type) == value)
			{
				return;
			}
			int first = effects.Count;
			while (!HasHandler && first > 0 && effects[first - 1] is { Kind: EffectKind.ClassInitialization, Way: null })
			{
				first--;
			}
			int count = effects.Count - first;
			if (count > 0 && !IsReadAfter(value, epochs.Count - count))
			{
				ImmutableArray<Effect> initializations = [.. effects.Skip(first)];
				effects.RemoveRange(first, count);
				memory = epochs[^count].End;
				epochs.RemoveRange(epochs.Count - count, count);
				Store(origin, address, type, value);
				foreach (Effect initialization in initializations)
				{
					effects.Add(initialization);
					StartEpoch(VariableUse.None);
				}
				return;
			}
		}
		if (effects.Count == 0 || effects[^1].Kind is not EffectKind.Store)
		{
			firstStore = effects.Count;
			memoryBeforeStores = memory;
		}
		if (StoreOrder.FindPosition(terms, effects, firstStore, address, type, value) is not { } position)
		{
			return;
		}
		effects.Insert(position, new Effect(EffectKind.Store, origin, [address, value], type));
		if (position == effects.Count - 1)
		{
			memory = terms.MemoryUpdate(memory, address, type, value);
			return;
		}
		memory = memoryBeforeStores;
		foreach (Effect store in effects.Skip(firstStore))
		{
			memory = terms.MemoryUpdate(memory, store.Arguments[0], store.Type!, store.Arguments[1]);
		}
	}

	/// <summary>
	/// Whether a value has something that was read from memory after an epoch.
	/// </summary>
	private bool IsReadAfter(Term value, int epoch)
	{
		HashSet<Term> visited = [];
		HashSet<Term> later = [.. Enumerable.Range(epoch + 1, epochs.Count - epoch).Select(e => terms.Memory(block, e))];
		return Visit(value);

		bool Visit(Term term)
		{
			return visited.Add(term) && (later.Contains(term) || term.Arguments.Any(Visit));
		}
	}

	/// <summary>
	/// Calls a method directly.
	/// </summary>
	/// <param name="origin">The address or index of the instruction.</param>
	/// <param name="method">The method.</param>
	/// <param name="arguments">One term per IL argument, with the width of its type.</param>
	/// <param name="evidence">How the method was identified.</param>
	/// <param name="frames">See <see cref="Effect.Frames"/>.</param>
	/// <param name="neverThrows">Whether the method is known not to throw.</param>
	/// <returns>The return value, or null if there is none.</returns>
	public Term? Call(long origin, ManagedMethod method, ImmutableArray<Term> arguments, CalleeEvidence evidence = CalleeEvidence.None, ImmutableArray<CalleeFrame> frames = default, bool neverThrows = false)
	{
		Term? result = Call(EffectKind.Call, origin, method, arguments, evidence, frames);
		if (neverThrows)
		{
			effects[^1] = effects[^1].WithoutException();
		}
		return result;
	}

	/// <summary>
	/// Creates the delegate for a lambda expression unless a static field has it already.
	/// </summary>
	/// <param name="origin">The address or index of the instruction.</param>
	/// <param name="type">The type of the delegate.</param>
	/// <param name="cache">The address of the field for the delegate.</param>
	/// <param name="instance">The address of the field with the object on which the method runs.</param>
	/// <param name="lambda">The handle of the method.</param>
	/// <returns>The delegate.</returns>
	public Term CacheLambda(long origin, ManagedType type, Term cache, Term instance, Term lambda)
	{
		Term result = CreateResult(type);
		effects.Add(new Effect(EffectKind.LambdaCache, origin, [cache, instance, lambda], type, null, RuntimeException.None, result, way: Way));
		nonNull.Add(result);
		StartEpoch(VariableUse.None);
		return result;
	}

	/// <summary>
	/// Calls a method through the table of its receiver. The caller has already recorded the null check.
	/// </summary>
	/// <inheritdoc cref="Call(long, ManagedMethod, ImmutableArray{Term}, CalleeEvidence)"/>
	public Term? VirtualCall(long origin, ManagedMethod method, ImmutableArray<Term> arguments, CalleeEvidence evidence = CalleeEvidence.None)
	{
		return Call(EffectKind.VirtualCall, origin, method, arguments, evidence, []);
	}

	/// <summary>
	/// Creates an object without calling a constructor. The class is initialized afterwards.
	/// </summary>
	public Term Allocate(long origin, ManagedType type)
	{
		return Create(EffectKind.Allocate, origin, [], type, type);
	}

	/// <summary>
	/// Creates an array.
	/// </summary>
	/// <param name="origin">The address or index of the instruction.</param>
	/// <param name="arrayType">The type of the array.</param>
	/// <param name="length">The length, with width 32.</param>
	public Term AllocateArray(long origin, ManagedType arrayType, Term length)
	{
		return Create(EffectKind.AllocateArray, origin, [length], arrayType.ElementType ?? throw new ArgumentException($"{arrayType} is not an array.", nameof(arrayType)), arrayType);
	}

	/// <summary>
	/// Copies a value into a new object. The type is initialized afterwards.
	/// </summary>
	/// <param name="origin">The address or index of the instruction.</param>
	/// <param name="type">The type of the value.</param>
	/// <param name="value">The value.</param>
	/// <param name="objectType">The type <see cref="object"/>, which is the static type of the result.</param>
	public Term Box(long origin, ManagedType type, Term value, ManagedType objectType)
	{
		return Create(EffectKind.Box, origin, [value], type, objectType);
	}

	/// <summary>
	/// The type of the value in an object that the block has created from it, or null. No other type can be derived from it, so the methods
	/// that virtual calls on the object reach are known.
	/// </summary>
	public ManagedType? FindBoxed(Term reference)
	{
		return reference.Kind is TermKind.Result ? effects.Find(e => e.Kind is EffectKind.Box && e.Result == reference)?.Type : null;
	}

	/// <summary>
	/// Runs the static constructor of a class, unless it has certainly run already.
	/// </summary>
	public void InitializeClass(long origin, ManagedType type)
	{
		if (initialized.Add(type))
		{
			effects.Add(new Effect(EffectKind.ClassInitialization, origin, [], type, way: Way));
			StartEpoch(VariableUse.None);
		}
	}

	/// <summary>
	/// Throws if a reference is null, unless it certainly is not.
	/// </summary>
	/// <remarks>
	/// If the reference is the result of a type test, the object behind it is not null either and has the type. When the object itself was
	/// checked right before, one check of the result says it all: both throw the same exception.
	/// </remarks>
	public void CheckNotNull(long origin, Term reference)
	{
		Term? tested = ConditionFacts.FindTested(reference);
		if (tested is not null && nonNull.Contains(tested) && IsRefuted(terms.Not(reference.Arguments[0])))
		{
			return;
		}
		if (nonNull.Add(reference))
		{
			if (tested is not null)
			{
				if (effects is [.., { Kind: EffectKind.NullCheck } last] && last.Arguments[0] == tested && ExceptionWay.AreSame(last.Way, Way))
				{
					effects.RemoveAt(effects.Count - 1);
				}
				nonNull.Add(tested);
				Refute(terms.Not(reference.Arguments[0]));
			}
			effects.Add(new Effect(EffectKind.NullCheck, origin, [reference], way: Way));
		}
	}

	/// <summary>
	/// Throws an exception if a condition holds, unless it certainly does not.
	/// </summary>
	public void ThrowIf(long origin, Term condition, RuntimeException exception)
	{
		if (!IsRefuted(condition))
		{
			Refute(condition);
			effects.Add(new Effect(EffectKind.ThrowIf, origin, [condition], exception: exception, way: Way));
		}
	}

	/// <summary>
	/// Throws an exception if an index is not in an array, unless it certainly is. The caller has already recorded the null check.
	/// </summary>
	/// <param name="origin">The address or index of the instruction.</param>
	/// <param name="array">The array.</param>
	/// <param name="index">The index, with width 32.</param>
	public void CheckIndex(long origin, Term array, Term index)
	{
		ThrowIf(origin, terms.IsOutOfRange(array, index), RuntimeException.IndexOutOfRange);
	}

	/// <summary>
	/// Throws an <see cref="InvalidCastException"/> if an object is not an instance of a type. Null passes.
	/// </summary>
	/// <remarks>
	/// Which of the two is tested first does not matter, because only one of them can fail. If the check for null comes right before,
	/// it is therefore put behind, where the source has it.
	/// </remarks>
	/// <param name="origin">The address or index of the instruction.</param>
	/// <param name="reference">The object.</param>
	/// <param name="type">The type.</param>
	public void CheckCast(long origin, Term reference, ManagedType type)
	{
		CheckUnlessNull(origin, reference, terms.IsInstance(reference, type), RuntimeException.InvalidCast);
	}

	/// <summary>
	/// Throws an <see cref="ArrayTypeMismatchException"/> if an object does not have the type of the elements of an array. Null passes,
	/// and so does everything if the static type of the elements says enough.
	/// </summary>
	/// <param name="origin">The address or index of the instruction.</param>
	/// <param name="array">The array.</param>
	/// <param name="elementType">The static type of its elements.</param>
	/// <param name="reference">The object that is to be stored.</param>
	public void CheckElement(long origin, Term array, ManagedType elementType, Term reference)
	{
		if (!elementType.IsExact)
		{
			CheckUnlessNull(origin, reference, terms.FitsArray(reference, array), RuntimeException.ArrayTypeMismatch);
		}
	}

	private void CheckUnlessNull(long origin, Term reference, Term isRight, RuntimeException exception)
	{
		bool wasChecked = effects is [.., { Kind: EffectKind.NullCheck } last] && last.Arguments[0] == reference && ExceptionWay.AreSame(last.Way, Way);
		if (IsRefuted(ConditionFacts.GetMismatch(terms, reference, isRight, nonNull.Contains(reference))))
		{
			return;
		}
		if (wasChecked)
		{
			Effect check = effects[^1];
			effects.RemoveAt(effects.Count - 1);
			ThrowIf(origin, ConditionFacts.GetMismatch(terms, reference, isRight, false), exception);
			effects.Add(check);
		}
		else
		{
			ThrowIf(origin, ConditionFacts.GetMismatch(terms, reference, isRight, nonNull.Contains(reference)), exception);
		}
	}

	/// <summary>
	/// The conditions about the type of an object that certainly do not hold, in the order in which the block found out.
	/// </summary>
	public IReadOnlyList<Term> GetTypeTests(Term reference)
	{
		return typeTests is not null && typeTests.TryGetValue(reference, out List<Term>? conditions) ? conditions : [];
	}

	private void Refute(Term condition)
	{
		if (refuted.Add(condition) && ConditionFacts.FindSubject(condition) is { } reference)
		{
			typeTests ??= [];
			if (!typeTests.TryGetValue(reference, out List<Term>? conditions))
			{
				conditions = [];
				typeTests.Add(reference, conditions);
			}
			conditions.Add(condition);
		}
	}

	/// <summary>
	/// Whether a condition certainly does not hold at this point.
	/// </summary>
	public bool IsRefuted(Term condition)
	{
		return refuted.Contains(condition) || ConditionFacts.IsRefuted(refuted, nonNull.Contains, condition);
	}

	/// <summary>
	/// Orders the memory accesses before and after this point.
	/// </summary>
	public void MemoryBarrier(long origin)
	{
		effects.Add(new Effect(EffectKind.MemoryBarrier, origin, []));
		StartEpoch(VariableUse.None);
	}

	private Term? Call(EffectKind kind, long origin, ManagedMethod method, ImmutableArray<Term> arguments, CalleeEvidence evidence, ImmutableArray<CalleeFrame> frames)
	{
		if (arguments.Length != method.ArgumentTypes.Length)
		{
			throw new ArgumentException($"{method} has {method.ArgumentTypes.Length} arguments, not {arguments.Length}.", nameof(arguments));
		}
		for (int i = 0; i < arguments.Length; i++)
		{
			// Code in place of a call can have a structure in registers whose address the method wants.
			bool isStructure = evidence is CalleeEvidence.InlinedCode or CalleeEvidence.InlinedValue && arguments[i].Type == method.ArgumentTypes[i].ElementType;
			if (arguments[i].Width != method.ArgumentTypes[i].Width && !isStructure)
			{
				throw new ArgumentException($"Argument {i} of {method} has {arguments[i].Width} bits.", nameof(arguments));
			}
		}
		Term? result = method.ReturnType.Kind is ManagedTypeKind.Void ? null : CreateResult(method.ReturnType);
		effects.Add(new Effect(kind, origin, arguments, null, method, RuntimeException.None, result, evidence, Way, frames));
		if (evidence is not CalleeEvidence.InlinedValue)
		{
			StartEpoch(VariableUse.Find(method, arguments));
		}
		return result;
	}

	private Term CreateResult(ManagedType type)
	{
		Term result = terms.Result(block, results.Count, type);
		results.Add(result.Kind is TermKind.ZeroExtend ? result.Arguments[0] : result);
		return result;
	}

	private Term Create(EffectKind kind, long origin, ImmutableArray<Term> arguments, ManagedType type, ManagedType resultType)
	{
		Term result = IsCountedApart is not null && IsCountedApart.Invoke(kind, type) ? terms.Result(ApartBlock, countedApart++, resultType) : CreateResult(resultType);
		effects.Add(new Effect(kind, origin, arguments, type, null, RuntimeException.None, result, way: Way));
		if (kind is not EffectKind.Box || !type.IsNullable)
		{
			// A nullable value that is empty becomes null.
			nonNull.Add(result);
		}
		if (kind is not EffectKind.AllocateArray && type.HasStaticConstructor && initialized.Add(type))
		{
			StartEpoch(VariableUse.None);
		}
		return result;
	}

	/// <summary>
	/// Forgets what is in memory, except for the variables of the frame that a step does not use.
	/// </summary>
	private void StartEpoch(VariableUse use)
	{
		epochs.Add((memory, use));
		memory = terms.Memory(block, epochs.Count);
	}

	/// <summary>
	/// The number of epochs before a memory. Zero if it is from another block, because nobody knows here what has happened there.
	/// </summary>
	private int CountEpochsBefore(Term memory)
	{
		while (memory.Kind is TermKind.MemoryUpdate)
		{
			memory = memory.Arguments[0];
		}
		int epoch = (int)(memory.Value & uint.MaxValue);
		return (int)(memory.Value >> 32) == block && epoch <= epochs.Count ? epoch : 0;
	}

	/// <summary>
	/// Whether a value is what an address held at the start of an epoch, and not something that was stored there, which can have been
	/// read from another place at the same time.
	/// </summary>
	private static bool IsFromStart(Term value, Term address)
	{
		// A bool is a single bit inside an extension.
		Term leaf = value.Kind is TermKind.ZeroExtend ? value.Arguments[0] : value;
		return leaf.Kind is TermKind.Load && leaf.Arguments[0].Kind is TermKind.Memory && leaf.Arguments[1] == address;
	}
}
