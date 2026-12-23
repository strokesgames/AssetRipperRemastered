using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// Finds out what holds on every way into a block.
/// </summary>
/// <remarks>
/// A place that has the same portable value on all ways keeps it. Another place becomes a parameter with the narrowest width that
/// all values have, and two places that are equal on every way share one. A place that is undefined on any way is undefined.
/// <para>
/// A variable goes on if all ways have it, and its value is in memory then. If only some have it, its place is an ordinary one from here
/// on, with the value of the variable on these ways.
/// </para>
/// </remarks>
internal sealed class BlockJoin
{
	private const int LargestStackPiece = 16;
	private static readonly ImmutableArray<int> Widths = [1, 8, 16, 32, 64];
	private readonly LiftingContext context;
	private readonly TermFactory terms;
	private readonly int block;
	private readonly BlockEntry? previous;
	private readonly ImmutableArray<BlockWay> ways;
	private readonly bool canReadAgain;
	private readonly ImmutableArray<StackVariable> variables;
	private readonly List<KnownPart> parts = [];
	private readonly List<(BlockParameter Parameter, Term[] Values)> parameters = [];

	private BlockJoin(LiftingContext context, int block, ImmutableArray<BlockWay> ways, BlockEntry? previous, bool canReadAgain)
	{
		this.canReadAgain = canReadAgain;
		this.context = context;
		this.block = block;
		this.ways = ways;
		this.previous = previous;
		terms = context.Terms;
		variables = [.. ways[0].Variables.Where(v => ways.All(w => w.Variables.Contains(v)))];
	}

	/// <summary>
	/// Joins the ways into a block.
	/// </summary>
	/// <param name="context">The method.</param>
	/// <param name="block">The number of the block, for its parameters.</param>
	/// <param name="edges">The ways, at least one.</param>
	/// <param name="previous">What was known before, or null for the first time.</param>
	/// <param name="canReadAgain">Whether a value that every way has read from the same place is the one that is there now.</param>
	public static BlockEntry Run(LiftingContext context, int block, IEnumerable<FlowEdge> edges, BlockEntry? previous, bool canReadAgain = false)
	{
		List<BlockWay> ways = [.. edges.Select(e => new BlockWay(context, e))];
		if (previous is not null)
		{
			ways.Add(new BlockWay(context, previous));
		}
		return new BlockJoin(context, block, [.. ways], previous, canReadAgain).Run();
	}

	private BlockEntry Run()
	{
		bool areExposed = ways.Any(w => w.AreVariablesExposed);
		if (areExposed && ways.Any(w => w.Variables.Length > variables.Length))
		{
			throw new StubException(StubReason.StackAddressEscapes, "the address of a variable is still in use");
		}
		foreach (NativeRegister register in context.Services.Convention.Registers.All.OrderBy(r => r.IsVector))
		{
			AddPlace(StateLocation.ForRegister(register));
		}
		ComparisonFlags flags = AddFlags();
		foreach ((int offset, int size) in GetStackPieces())
		{
			AddPlace(new StateLocation(StateLocationKind.Stack, offset, size * 8));
		}
		RelatePlaces();
		return new BlockEntry([.. parameters.Select(p => p.Parameter)], [.. parts], flags, GetNonNull(), GetConditions(), GetZeros(),
			[.. ways[0].InitializedClasses.Where(t => ways.All(w => w.InitializedClasses.Contains(t))).OrderBy(t => t.ToString(), StringComparer.Ordinal)],
			[.. ways[0].LoadedSlots.Where(s => ways.All(w => w.LoadedSlots.Contains(s))).Order()],
			variables, areExposed);
	}

	/// <summary>
	/// Adds what is known about a place.
	/// </summary>
	/// <returns>Whether all of its bits are known.</returns>
	private bool AddPlace(StateLocation location)
	{
		Term[] values = new Term[ways.Length];
		int width = location.Width;
		for (int i = 0; i < ways.Length; i++)
		{
			if (ways[i].GetKnown(location) is not { } known)
			{
				return false;
			}
			values[i] = known;
			width = int.Min(width, known.Width);
		}
		for (; width >= 8; width /= 2)
		{
			Term[] low = [.. values.Select(v => terms.Truncate(v, width))];
			Term? value = Array.TrueForAll(low, v => v == low[0]) && context.IsPortable(low[0]) ? low[0]
				: canReadAgain && FindInMemory(low) is { } current ? current
				: Array.Exists(low, v => v.Contains(TermContents.Inexpressible)) ? null
				: AddParameter(location, low, width);
			if (value is not null)
			{
				parts.Add(new KnownPart(location, 0, value));
				return width == location.Width;
			}
		}
		return false;
	}

	/// <summary>
	/// The field that a place holds on every way, read at the start of the block, or null.
	/// </summary>
	/// <remarks>
	/// For <c>i &lt; items.Length</c>, a compiler reads the field once before the loop and once at the end of each round. It is always
	/// the value that the field has when a round starts, which is what the source says.
	/// </remarks>
	private Term? FindInMemory(Term[] values)
	{
		Term memory = terms.Memory(block, 0);
		if (values[0].Kind is not TermKind.Load || !IsPath(values[0]))
		{
			return null;
		}
		Term current = Replace(values[0], memory);
		for (int i = 0; i < values.Length; i++)
		{
			if (Replace(current, ways[i].Memory ?? memory) != values[i])
			{
				return null;
			}
		}
		return current;

		bool IsPath(Term term)
		{
			return term.Kind is TermKind.Memory or TermKind.MemoryUpdate || context.IsPortable(term) || (term.Kind is TermKind.Load or TermKind.FieldAddress && term.Arguments.All(IsPath));
		}

		Term Replace(Term term, Term other)
		{
			return term.Kind switch
			{
				TermKind.Memory or TermKind.MemoryUpdate => other,
				TermKind.Load => terms.Load(other, Replace(term.Arguments[1], other), (ManagedType)term.Tag!),
				TermKind.FieldAddress when !term.Arguments.IsEmpty => terms.FieldAddress(Replace(term.Arguments[0], other), (ManagedField)term.Tag!),
				_ => term,
			};
		}
	}

	/// <summary>
	/// Finds or creates the parameter for a place.
	/// </summary>
	/// <returns>The value of the place, or null if the values do not go together.</returns>
	private Term? AddParameter(StateLocation location, Term[] values, int width)
	{
		(int narrow, bool isSigned) = FindExtension(values, width);
		Term[] arguments = [.. values.Select(v => terms.Truncate(v, narrow))];
		foreach ((BlockParameter known, Term[] others) in parameters)
		{
			if (others.AsSpan().SequenceEqual(arguments))
			{
				return Extend(known.Symbol, width, isSigned);
			}
		}
		if (!TryFindType(location, arguments, out ManagedType? type, out bool hasConflict))
		{
			return null;
		}
		BlockParameter parameter = new(terms.Symbol(block, location.Number, narrow, type), location, 0, hasConflict);
		parameters.Add((parameter, arguments));
		return Extend(parameter.Symbol, width, isSigned);
	}

	/// <summary>
	/// The narrowest width from which all values are extended in the same way.
	/// </summary>
	private (int Width, bool IsSigned) FindExtension(Term[] values, int width)
	{
		if (Array.Exists(values, v => v.IsReference))
		{
			return (width, false);
		}
		// Constants alone do not tell how wide the variable is. It is an int more often than anything else.
		int minimum = Array.TrueForAll(values, v => v.IsConstant) ? 32
			: Array.Exists(values, v => !v.IsConstant && TermFacts.GetUnsignedWidth(v) == 1) ? 1
			: 8;
		foreach (int narrow in Widths)
		{
			if (narrow >= minimum && narrow < width)
			{
				if (AreExtended(narrow, false))
				{
					return (narrow, false);
				}
				if (narrow > 1 && AreExtended(narrow, true))
				{
					return (narrow, true);
				}
			}
		}
		return (width, false);

		bool AreExtended(int narrow, bool isSigned)
		{
			for (int i = 0; i < values.Length; i++)
			{
				if (!ways[i].AreSame(Extend(terms.Truncate(values[i], narrow), width, isSigned), values[i]))
				{
					return false;
				}
			}
			return true;
		}
	}

	/// <summary>
	/// Finds places that go up and down together with another number: the address of an element with the index, for example.
	/// </summary>
	/// <remarks>
	/// Such a place needs no parameter of its own, and the source has no variable for it.
	/// </remarks>
	private void RelatePlaces()
	{
		for (int i = 0; i < parts.Count; i++)
		{
			KnownPart part = parts[i];
			if (part.Low != 0 || part.Value.Width != 64 || FindParameter(part.Value) is not { } own)
			{
				continue;
			}
			Term[] values = [.. own.Values.Select(v => Extend(part.Value, own.Parameter.Symbol, v))];
			foreach ((BlockParameter number, Term[] counts) in parameters)
			{
				if (number != own.Parameter && number.Symbol.Width == 32 && !IsMadeFrom(counts, own.Values) && FindRelation(values, counts) is { } relation)
				{
					parts[i] = part with { Value = relation.Apply(terms, number.Symbol) };
					break;
				}
			}
		}
		RelateLengths();
		parameters.RemoveAll(p => !parts.Any(k => Mentions(k.Value, p.Parameter.Symbol)));
	}

	/// <summary>
	/// Whether a number is another one plus something, on the only way into the block. Then the source has the other one, and it does not
	/// follow from the sum: <c>c - 48</c> is made from <c>c</c>.
	/// </summary>
	private bool IsMadeFrom(Term[] numbers, Term[] others)
	{
		return ways.Length == 1 && numbers[0].Kind is TermKind.Linear && !others[0].IsConstant && others[0].Width <= numbers[0].Width && Mentions(numbers[0], others[0]);
	}

	/// <summary>
	/// Finds places that hold the length of an array that is in another place. The length never changes, so the source has no variable
	/// for it, but a compiler reads it only once.
	/// </summary>
	private void RelateLengths()
	{
		for (int i = 0; i < parts.Count; i++)
		{
			KnownPart part = parts[i];
			if (FindParameter(part.Value) is not { } own || FindMeasured(own.Values[0]) is not { } measured)
			{
				continue;
			}
			foreach ((BlockParameter array, Term[] arrays) in parameters)
			{
				if (array.Symbol.IsReference && arrays[0] == measured
					&& Enumerable.Range(0, ways.Length).All(w => own.Values[w] == Replace(own.Values[0], arrays[0], arrays[w])))
				{
					parts[i] = part with { Value = Extend(part.Value, own.Parameter.Symbol, Replace(own.Values[0], arrays[0], array.Symbol)) };
					break;
				}
			}
		}
	}

	/// <summary>
	/// The array whose length a value is, or null.
	/// </summary>
	private static Term? FindMeasured(Term value)
	{
		while (value.Kind is TermKind.ZeroExtend or TermKind.SignExtend)
		{
			value = value.Arguments[0];
		}
		return value.Kind is TermKind.ArrayLength ? value.Arguments[0] : null;
	}

	private Term Replace(Term value, Term old, Term replacement)
	{
		Dictionary<Term, Term> replacements = [];
		replacements.Add(old, replacement);
		return terms.Substitute(value, replacements);
	}

	/// <summary>
	/// The parameter whose value is in a place, maybe widened, or null.
	/// </summary>
	private (BlockParameter Parameter, Term[] Values)? FindParameter(Term value)
	{
		Term symbol = value.Kind is TermKind.ZeroExtend or TermKind.SignExtend ? value.Arguments[0] : value;
		if (symbol.Kind is not TermKind.Symbol || symbol.IsReference)
		{
			return null;
		}
		int index = parameters.FindIndex(p => p.Parameter.Symbol == symbol);
		return index < 0 ? null : parameters[index];
	}

	/// <summary>
	/// The value of a place if a parameter has a value.
	/// </summary>
	private Term Extend(Term place, Term symbol, Term value)
	{
		return place == symbol ? value : Extend(value, place.Width, place.Kind is TermKind.SignExtend);
	}

	/// <summary>
	/// Finds how a value follows from a number on every way.
	/// </summary>
	private LinearRelation? FindRelation(Term[] values, Term[] counts)
	{
		LinearRelation? relation = null;
		for (int i = 0; i < ways.Length && relation is null; i++)
		{
			relation = LinearRelation.Find(terms, ways[i].Expand(values[i]), ways[i].Expand(terms.SignExtend(counts[i], 64)));
			for (int j = 0; j < i && relation is null; j++)
			{
				relation = LinearRelation.Find((counts[j], values[j]), (counts[i], values[i]));
			}
		}
		return relation is not null && Enumerable.Range(0, ways.Length).All(i => ways[i].AreSame(relation.Apply(terms, counts[i]), values[i])) ? relation : null;
	}

	private static bool Mentions(Term term, Term wanted)
	{
		return term == wanted || term.Arguments.Any(a => Mentions(a, wanted));
	}

	private Term Extend(Term value, int width, bool isSigned)
	{
		return isSigned ? terms.SignExtend(value, width) : terms.ZeroExtend(value, width);
	}

	/// <summary>
	/// Finds the type of a parameter.
	/// </summary>
	/// <returns>False if some values are references and the others are not, or if the type of a reference is not known.</returns>
	private bool TryFindType(StateLocation location, Term[] values, out ManagedType? type, out bool hasConflict)
	{
		type = null;
		hasConflict = previous?.Parameters.FirstOrDefault(p => p.Source == location) is { HasTypeConflict: true };
		bool isReference = Array.Exists(values, v => v.IsReference);
		foreach (Term value in values)
		{
			ManagedType? own = ValueTypes.Find(context.Services.Model, value);
			if (isReference)
			{
				if (value.IsZero)
				{
					continue;
				}
				if (!value.IsReference || own is not { Kind: ManagedTypeKind.Reference })
				{
					return false;
				}
				type = type is null ? own : ValueTypes.GetCommonType(context.Services.Model, type, own);
			}
			else if (own is not null)
			{
				hasConflict |= own.Width != value.Width && !(own.IsBoolean && value.Width == 1) || (type is not null && type != own);
				type = own;
			}
		}
		if (hasConflict)
		{
			type = null;
		}
		return true;
	}

	/// <summary>
	/// Adds the numbers that the status flags compare.
	/// </summary>
	private ComparisonFlags AddFlags()
	{
		ComparisonFlags flags = ways[0].Flags;
		foreach (BlockWay way in ways)
		{
			if (way.FlagWidth != ways[0].FlagWidth || (way.Flags is ComparisonFlags.Floats) != (flags is ComparisonFlags.Floats))
			{
				return ComparisonFlags.None;
			}
			flags = way.Flags is ComparisonFlags.IntegersWithoutCarry ? way.Flags : flags;
		}
		if (flags is ComparisonFlags.None)
		{
			return flags;
		}
		int count = parts.Count;
		if (AddPlace(new StateLocation(StateLocationKind.Flag, 0, ways[0].FlagWidth)) && AddPlace(new StateLocation(StateLocationKind.Flag, 1, ways[0].FlagWidth)))
		{
			return flags;
		}
		parts.RemoveRange(count, parts.Count - count);
		return ComparisonFlags.None;
	}

	/// <summary>
	/// Divides the stack so that no piece contains parts of two values on any way.
	/// </summary>
	private List<(int Offset, int Size)> GetStackPieces()
	{
		SortedSet<int> bounds = [.. ways.SelectMany(w => w.StackRuns).Concat(variables.Select(v => (v.Offset, v.Offset + v.Size))).SelectMany(r => new int[] { r.Item1, r.Item2 })];
		List<(int, int)> pieces = [];
		int? last = null;
		foreach (int bound in bounds)
		{
			if (last is { } start && ways.All(w => w.StackRuns.Any(r => r.Start <= start && bound <= r.End)) && !variables.Any(v => v.Offset <= start && bound <= v.Offset + v.Size))
			{
				while (start < bound)
				{
					int size = LargestStackPiece;
					while (size > bound - start)
					{
						size /= 2;
					}
					pieces.Add((start, size));
					start += size;
				}
			}
			last = bound;
		}
		return pieces;
	}

	private ImmutableArray<Term> GetNonNull()
	{
		HashSet<Term> result = [.. ways[0].NonNull.Where(t => context.IsPortable(t) && ways.All(w => w.IsNonNull(t)))];
		foreach ((BlockParameter parameter, Term[] values) in parameters)
		{
			if (parameter.Symbol.IsReference && values.Zip(ways, (v, w) => w.IsNonNull(v)).All(n => n))
			{
				result.Add(parameter.Symbol);
			}
		}
		foreach (Term reference in ways[0].NonNull)
		{
			// Whoever reads the same field again gets the same object, as long as nothing has changed the memory.
			if (reference.Kind is TermKind.Load)
			{
				result.UnionWith(FindGeneral(reference, (w, t) => w.IsNonNull(t)));
			}
		}
		return [.. result.OrderBy(t => t.Id)];
	}

	/// <summary>
	/// The conditions that hold on every way, in terms of the parameters.
	/// </summary>
	private ImmutableArray<Term> GetConditions()
	{
		if (ways.Any(w => w.Conditions.Count == 0))
		{
			return [];
		}
		return [.. ways[0].Conditions.SelectMany(c => FindGeneral(c, (w, t) => w.Holds(t))).Distinct().OrderBy(t => t.Id)];
	}

	/// <summary>
	/// The values that are zero on every way, in terms of the parameters.
	/// </summary>
	private ImmutableArray<Term> GetZeros()
	{
		if (ways.Any(w => w.Zeros.Count == 0))
		{
			return [];
		}
		return [.. ways[0].Zeros.SelectMany(z => FindGeneral(z, (w, t) => t.IsZero || w.Zeros.Contains(t))).Distinct().OrderBy(t => t.Id)];
	}

	/// <summary>
	/// Says something about the first way in terms of the block, if it is true for every way then.
	/// </summary>
	/// <remarks>
	/// It can be about a value that has the same term everywhere, about one that is a parameter, or about one in memory. The same value can
	/// be both: machine code reads a field again that it has in a register, too.
	/// </remarks>
	/// <param name="fact">What holds on the first way.</param>
	/// <param name="holds">Whether it holds on a way.</param>
	/// <returns>The terms, or nothing if there are none.</returns>
	private IEnumerable<Term> FindGeneral(Term fact, Func<BlockWay, Term, bool> holds)
	{
		if (context.IsPortable(fact))
		{
			return ways.All(w => holds(w, fact)) ? [fact] : [];
		}
		Term memory = terms.Memory(block, 0);
		Dictionary<Term, Term> replacements = [];
		AddMemories(fact);
		AddParameters(false);
		Term? inMemory = Check(terms.Substitute(fact, replacements));
		AddParameters(true);
		Term? inParameters = Check(terms.Substitute(fact, replacements));
		return new Term?[] { inMemory, inParameters }.OfType<Term>().Distinct();

		Term? Check(Term general)
		{
			return !general.IsConstant && IsOwn(general) && Enumerable.Range(0, ways.Length).All(i => holds(ways[i], terms.Substitute(general, GetValues(i)))) ? general : null;
		}

		bool IsOwn(Term term)
		{
			return term == memory || context.IsPortable(term) || (term.Kind is TermKind.Symbol
				? parameters.Exists(p => p.Parameter.Symbol == term)
				: term.Kind is not (TermKind.Result or TermKind.Memory or TermKind.Undefined or TermKind.Runtime) && term.Arguments.All(IsOwn));
		}

		Dictionary<Term, Term> GetValues(int way)
		{
			Dictionary<Term, Term> result = parameters.ToDictionary(p => p.Parameter.Symbol, p => p.Values[way]);
			if (ways[way].Memory is { } end)
			{
				result.Add(memory, end);
			}
			return result;
		}

		void AddParameters(bool withLoads)
		{
			foreach ((BlockParameter parameter, Term[] values) in parameters)
			{
				if (!values[0].IsConstant && values[0].Contains(TermContents.Load) == withLoads)
				{
					replacements.TryAdd(values[0], parameter.Symbol);
				}
			}
		}

		void AddMemories(Term term)
		{
			if (term.Kind is TermKind.Memory or TermKind.MemoryUpdate)
			{
				replacements.TryAdd(term, memory);
				return;
			}
			foreach (Term argument in term.Arguments)
			{
				AddMemories(argument);
			}
		}
	}
}
