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
/// <para>
/// The address of an element of an array is no parameter, but it follows from those for the array and the index.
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
	private readonly bool readsZeroFlag;
	private readonly ImmutableArray<StackVariable> variables;
	private readonly List<KnownPart> parts = [];
	private readonly List<(BlockParameter Parameter, Term[] Values)> parameters = [];
	private readonly List<(StateLocation Location, Term[] Values)> addresses = [];

	// What is replaced to look at facts, once the parameters are known.
	private TermSubstitution? withoutLoads;
	private TermSubstitution? withLoads;
	private TermSubstitution[]? valuesOnWays;
	private readonly HashSet<Term> memoriesFound = [];

	// The values of one place on all ways, in full, shortened, and without their extension. There are too many places for new arrays.
	private readonly Term[] placeValues;
	private readonly Term[] lowValues;
	private readonly Term[] narrowValues;
	private readonly Dictionary<Term, bool> own = [];

	private BlockJoin(LiftingContext context, int block, ImmutableArray<BlockWay> ways, BlockEntry? previous, bool canReadAgain, bool readsZeroFlag)
	{
		this.readsZeroFlag = readsZeroFlag;
		this.canReadAgain = canReadAgain;
		this.context = context;
		this.block = block;
		this.ways = ways;
		this.previous = previous;
		terms = context.Terms;
		placeValues = new Term[ways.Length];
		lowValues = new Term[ways.Length];
		narrowValues = new Term[ways.Length];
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
		ImmutableArray<FlowEdge> all = [.. edges];
		List<BlockWay> ways = [.. all.Select(e => new BlockWay(context, e))];
		if (previous is not null)
		{
			ways.Add(new BlockWay(context, previous));
		}
		return new BlockJoin(context, block, [.. ways], previous, canReadAgain, context.Graph.FindBlock(all[0].Target) is { ReadsZeroFlag: true }).Run();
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
		AddAddresses();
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
		Term[] values = placeValues;
		int width = location.Width;
		for (int i = 0; i < ways.Length; i++)
		{
			if (ways[i].GetKnown(location) is not { } known)
			{
				FindAddresses(location);
				return false;
			}
			values[i] = known;
			width = int.Min(width, known.Width);
		}
		for (; width >= 8; width /= 2)
		{
			Term[] low = Truncate(values, width, lowValues);
			Term? value = AreEqual(low) && context.IsPortable(low[0]) ? low[0]
				: canReadAgain && FindInMemory(low) is { } current ? current
				: AddFieldAddress(location, low) is { } address ? address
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
	/// Notes the addresses in a place, if there is one on every way.
	/// </summary>
	private void FindAddresses(StateLocation location)
	{
		if (location.Width != 64 || location.Kind is not (StateLocationKind.General or StateLocationKind.Stack))
		{
			return;
		}
		Term[] values = new Term[ways.Length];
		for (int i = 0; i < ways.Length; i++)
		{
			if (ways[i].GetAddress(location) is not { } address)
			{
				return;
			}
			values[i] = address;
		}
		addresses.Add((location, values));
	}

	/// <summary>
	/// Keeps the addresses that follow from the parameters in the same way on every way into the block.
	/// </summary>
	private void AddAddresses()
	{
		Term memory = terms.Memory(block, 0);
		foreach ((StateLocation location, Term[] values) in addresses)
		{
			withLoads ??= CreateGeneral(true);
			valuesOnWays ??= [.. Enumerable.Range(0, ways.Length).Select(GetValues)];
			Term address = withLoads.Apply(values[0]);
			if (!address.Contains(TermContents.Load) && IsOwn(address, memory) && values.Index().All(v => valuesOnWays[v.Index].Apply(address) == v.Item))
			{
				parts.Add(new KnownPart(location, 0, address));
			}
		}
	}

	/// <summary>
	/// The lower bits of some values, which can be the values themselves. Nobody may change the result.
	/// </summary>
	private Term[] Truncate(Term[] values, int width, Term[] buffer)
	{
		Term[] result = values;
		for (int i = 0; i < values.Length; i++)
		{
			if (values[i].Width != width)
			{
				if (result == values)
				{
					values.CopyTo(buffer, 0);
					result = buffer;
				}
				result[i] = terms.Truncate(values[i], width);
			}
		}
		return result;
	}

	private static bool AreEqual(Term[] values)
	{
		foreach (Term value in values)
		{
			if (value != values[0])
			{
				return false;
			}
		}
		return true;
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
	/// Finds or creates a parameter for the object if a place has the address of the same field on every way.
	/// </summary>
	/// <remarks>
	/// For <c>target.Changed += handler;</c>, a compiler computes the address of the field only once. The source has a variable for the
	/// object at most.
	/// </remarks>
	/// <returns>The address, or null if the values are anything else.</returns>
	private Term? AddFieldAddress(StateLocation location, Term[] values)
	{
		Stack<Term> steps = [];
		while (Array.TrueForAll(values, v => BlockParameter.GetContainer(v) is not null && v.Kind == values[0].Kind && v.Tag == values[0].Tag && v.Value == values[0].Value))
		{
			steps.Push(values[0]);
			values = [.. values.Select(v => v.Arguments[0])];
		}
		if (steps.Count == 0 || Array.Exists(values, v => v.Contains(TermContents.Inexpressible)) || AddParameter(location, values, 64, steps.Count) is not { } address)
		{
			return null;
		}
		foreach (Term step in steps)
		{
			address = step.Kind is TermKind.FieldAddress ? terms.FieldAddress(address, (ManagedField)step.Tag!) : terms.Add(address, terms.Constant(step.Value, 64));
		}
		return address;
	}

	/// <summary>
	/// Finds or creates the parameter for a place.
	/// </summary>
	/// <param name="location">The place.</param>
	/// <param name="values">Its value on each way, or that of the object whose field it is the address of.</param>
	/// <param name="width">The number of bits.</param>
	/// <param name="depth">How many steps are between the two, see <see cref="BlockParameter.Depth"/>.</param>
	/// <returns>The value of the place, or null if the values do not go together.</returns>
	private Term? AddParameter(StateLocation location, Term[] values, int width, int depth = 0)
	{
		(int narrow, bool isSigned) = FindExtension(values, width);
		Term[] arguments = Truncate(values, narrow, narrowValues);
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
		BlockParameter parameter = new(terms.Symbol(block, location.Number, narrow, type), location, 0, hasConflict) { Depth = depth };
		parameters.Add((parameter, [.. arguments]));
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
		Term?[]?[] expandedNumbers = new Term?[parameters.Count][];
		for (int i = 0; i < parts.Count; i++)
		{
			KnownPart part = parts[i];
			if (part.Low != 0 || part.Value.Width != 64 || FindParameter(part.Value) is not { } own)
			{
				continue;
			}
			Term[] values = Extend(part.Value, own.Parameter.Symbol, own.Values);
			Term?[] expandedValues = new Term?[ways.Length];
			for (int j = 0; j < parameters.Count; j++)
			{
				(BlockParameter number, Term[] counts) = parameters[j];
				if (number != own.Parameter && number.Symbol.Width == 32 && !IsMadeFrom(counts, own.Values)
					&& FindRelation(values, counts, expandedValues, expandedNumbers[j] ??= new Term?[ways.Length]) is { } relation)
				{
					parts[i] = part with { Value = relation.Apply(terms, number.Symbol) };
					break;
				}
			}
		}
		RelateLengths();
		HashSet<Term> used = TermSearch.FindSymbols(parts.Select(p => p.Value));
		parameters.RemoveAll(p => !used.Contains(p.Parameter.Symbol));
	}

	/// <summary>
	/// Whether a number is another one plus something, on the only way into the block. Then the source has the other one, and it does not
	/// follow from the sum: <c>c - 48</c> is made from <c>c</c>.
	/// </summary>
	private bool IsMadeFrom(Term[] numbers, Term[] others)
	{
		return ways.Length == 1 && numbers[0].Kind is TermKind.Linear && !others[0].IsConstant && others[0].Width <= numbers[0].Width && TermSearch.Mentions(numbers[0], others[0]);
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
				if (array.Symbol.IsReference && arrays[0] == measured && AreLengths(own.Values, arrays))
				{
					parts[i] = part with { Value = Extend(part.Value, own.Parameter.Symbol, Replace(own.Values[0], arrays[0], array.Symbol)) };
					break;
				}
			}
		}
	}

	/// <summary>
	/// Whether values follow from arrays in the same way as the first one follows from the first array.
	/// </summary>
	private bool AreLengths(Term[] values, Term[] arrays)
	{
		for (int i = 0; i < values.Length; i++)
		{
			if (values[i] != Replace(values[0], arrays[0], arrays[i]))
			{
				return false;
			}
		}
		return true;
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
		foreach ((BlockParameter Parameter, Term[]) parameter in parameters)
		{
			if (parameter.Parameter.Symbol == symbol)
			{
				return parameter;
			}
		}
		return null;
	}

	private Term[] Extend(Term place, Term symbol, Term[] values)
	{
		Term[] result = new Term[values.Length];
		for (int i = 0; i < result.Length; i++)
		{
			result[i] = Extend(place, symbol, values[i]);
		}
		return result;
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
	/// <param name="values">The value on each way.</param>
	/// <param name="counts">The number on each way.</param>
	/// <param name="expandedValues">The values as sums of numbers with 64 bits, as far as somebody needed them.</param>
	/// <param name="expandedCounts">The same for the numbers.</param>
	private LinearRelation? FindRelation(Term[] values, Term[] counts, Term?[] expandedValues, Term?[] expandedCounts)
	{
		LinearRelation? relation = null;
		for (int i = 0; i < ways.Length && relation is null; i++)
		{
			relation = LinearRelation.Find(terms, expandedValues[i] ??= ways[i].Expand(values[i]), expandedCounts[i] ??= ways[i].Expand(terms.SignExtend(counts[i], 64)));
			for (int j = 0; j < i && relation is null; j++)
			{
				relation = LinearRelation.Find((counts[j], values[j]), (counts[i], values[i]));
			}
		}
		return relation is not null && Enumerable.Range(0, ways.Length).All(i => ways[i].AreSame(relation.Apply(terms, counts[i]), values[i])) ? relation : null;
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
		else if (isReference && type is not null)
		{
			type = FindCastType(values, type) ?? type;
		}
		return true;
	}

	/// <summary>
	/// The type that one way has and to which all others that have another type have cast their object, or null.
	/// </summary>
	/// <remarks>
	/// For <c>unit ??= (Unit)Load();</c>, the object that comes from the cast is still only an <see cref="object"/> in the machine code.
	/// </remarks>
	/// <param name="values">The value of the parameter on each way.</param>
	/// <param name="common">The type that all of them have without the casts.</param>
	private ManagedType? FindCastType(Term[] values, ManagedType common)
	{
		ManagedModel model = context.Services.Model;
		ManagedType?[] types = [.. values.Select(v => v.IsZero ? null : ValueTypes.Find(model, v))];
		return types.FirstOrDefault(wanted => wanted is not null && wanted != common && Enumerable.Range(0, values.Length).All(i => types[i] is not { } own
			|| model.IsAssignable(own, wanted)
			|| (ways[i].FindCast(values[i]) is { } cast && model.IsAssignable(cast, wanted))));
	}

	/// <summary>
	/// Adds what is known about the status flags.
	/// </summary>
	/// <remarks>
	/// For <c>a == b</c> with two objects of Unity, compilers write three comparisons, each on a way of its own, and one instruction for all
	/// of them that reads the zero flag. There are no two numbers then that the ways have in common, but the answer is a bit on each.
	/// </remarks>
	private ComparisonFlags AddFlags()
	{
		ComparisonFlags flags = AddComparison();
		return flags is ComparisonFlags.None && readsZeroFlag && AddPlace(StateLocation.ZeroFlag) ? ComparisonFlags.Zero : flags;
	}

	/// <summary>
	/// Adds the numbers that the status flags compare.
	/// </summary>
	private ComparisonFlags AddComparison()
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
		List<int> bounds = [];
		foreach (BlockWay way in ways)
		{
			foreach ((int start, int end) in way.StackRuns)
			{
				bounds.Add(start);
				bounds.Add(end);
			}
		}
		foreach (StackVariable variable in variables)
		{
			bounds.Add(variable.Offset);
			bounds.Add(variable.Offset + variable.Size);
		}
		bounds.Sort();
		List<(int, int)> pieces = [];
		int? last = null;
		foreach (int bound in bounds)
		{
			if (last == bound)
			{
				continue;
			}
			if (last is { } start && AreKnown(start, bound))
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

	/// <summary>
	/// Whether a part of the stack belongs to a single value on every way, and not to a variable.
	/// </summary>
	private bool AreKnown(int start, int end)
	{
		foreach (StackVariable variable in variables)
		{
			if (variable.Offset <= start && end <= variable.Offset + variable.Size)
			{
				return false;
			}
		}
		foreach (BlockWay way in ways)
		{
			bool isKnown = false;
			for (int i = 0; !isKnown && i < way.StackRuns.Count; i++)
			{
				isKnown = way.StackRuns[i].Start <= start && end <= way.StackRuns[i].End;
			}
			if (!isKnown)
			{
				return false;
			}
		}
		return true;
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
		withoutLoads ??= CreateGeneral(false);
		withLoads ??= CreateGeneral(true);
		AddMemories(fact);
		Term? inMemory = Check(withoutLoads.Apply(fact));
		Term? inParameters = Check(withLoads.Apply(fact));
		return inMemory is null ? inParameters is null ? [] : [inParameters]
			: inParameters is null || inParameters == inMemory ? [inMemory] : [inMemory, inParameters];

		Term? Check(Term general)
		{
			if (general.IsConstant || !IsOwn(general, memory))
			{
				return null;
			}
			valuesOnWays ??= [.. Enumerable.Range(0, ways.Length).Select(GetValues)];
			for (int i = 0; i < ways.Length; i++)
			{
				if (!holds(ways[i], valuesOnWays[i].Apply(general)))
				{
					return null;
				}
			}
			return general;
		}

		// The conditions of a hash function consist of values that share most of their parts, so each of them is looked at only once.
		void AddMemories(Term term)
		{
			if (!memoriesFound.Add(term))
			{
				return;
			}
			if (term.Kind is TermKind.Memory or TermKind.MemoryUpdate)
			{
				withoutLoads!.Set(term, memory);
				withLoads!.Set(term, memory);
				return;
			}
			foreach (Term argument in term.Arguments)
			{
				AddMemories(argument);
			}
		}
	}

	/// <summary>
	/// Whether a term consists of nothing but what the block starts with.
	/// </summary>
	private bool IsOwn(Term term, Term memory)
	{
		if (own.TryGetValue(term, out bool result))
		{
			return result;
		}
		if (term.Kind is TermKind.Symbol)
		{
			result = parameters.Exists(p => p.Parameter.Symbol == term);
		}
		else if (term == memory || context.IsPortable(term))
		{
			result = true;
		}
		else if (term.Kind is not (TermKind.Result or TermKind.Memory or TermKind.Undefined or TermKind.Runtime))
		{
			result = true;
			for (int i = 0; result && i < term.Arguments.Length; i++)
			{
				result = IsOwn(term.Arguments[i], memory);
			}
		}
		own.Add(term, result);
		return result;
	}

	/// <summary>
	/// What replaces the values of the first way in a fact, so that it can hold on the others, too.
	/// </summary>
	/// <param name="withLoads">Whether a value that was read from memory becomes the parameter that has it, or is read again.</param>
	private TermSubstitution CreateGeneral(bool withLoads)
	{
		TermSubstitution result = new(terms);
		// If two parameters have the same value, the first one counts.
		foreach ((BlockParameter parameter, Term[] values) in Enumerable.Reverse(parameters))
		{
			if (!values[0].IsConstant && (withLoads || !values[0].Contains(TermContents.Load)))
			{
				result.Set(values[0], parameter.Symbol);
			}
		}
		return result;
	}

	/// <summary>
	/// The values of the parameters and the memory on a way.
	/// </summary>
	private TermSubstitution GetValues(int way)
	{
		TermSubstitution result = new(terms);
		foreach ((BlockParameter parameter, Term[] values) in parameters)
		{
			result.Set(parameter.Symbol, values[way]);
		}
		if (ways[way].Memory is { } end)
		{
			result.Set(terms.Memory(block, 0), end);
		}
		return result;
	}
}
