using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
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
	private readonly ImmutableArray<StackVariable> variables;
	private readonly List<KnownPart> parts = [];
	private readonly List<(BlockParameter Parameter, Term[] Values)> parameters = [];

	private BlockJoin(LiftingContext context, int block, ImmutableArray<BlockWay> ways, BlockEntry? previous)
	{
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
	public static BlockEntry Run(LiftingContext context, int block, IEnumerable<FlowEdge> edges, BlockEntry? previous)
	{
		List<BlockWay> ways = [.. edges.Select(e => new BlockWay(context, e))];
		if (previous is not null)
		{
			ways.Add(new BlockWay(context, previous));
		}
		return new BlockJoin(context, block, [.. ways], previous).Run();
	}

	private BlockEntry Run()
	{
		bool areExposed = ways.Any(w => w.AreVariablesExposed);
		if (areExposed && ways.Any(w => w.Variables.Length > variables.Length))
		{
			throw new StubException(StubReason.StackAddressEscapes, "the address of a variable is still in use");
		}
		for (int i = 0; i < NativeState.RegisterCount; i++)
		{
			AddPlace(StateLocation.ForRegister(StateLocationKind.General, i));
		}
		for (int i = 0; i < NativeState.RegisterCount; i++)
		{
			AddPlace(StateLocation.ForRegister(StateLocationKind.Vector, i));
		}
		ComparisonFlags flags = AddFlags();
		foreach ((int offset, int size) in GetStackPieces())
		{
			AddPlace(new StateLocation(StateLocationKind.Stack, offset, size * 8));
		}
		return new BlockEntry([.. parameters.Select(p => p.Parameter)], [.. parts], flags, GetNonNull(), GetConditions(),
			[.. ways[0].InitializedClasses.Where(t => ways.All(w => w.InitializedClasses.Contains(t))).OrderBy(t => t.ToString(), StringComparer.Ordinal)],
			[.. ways[0].LoadedSlots.Where(s => ways.All(w => w.LoadedSlots.Contains(s))).Order()],
			ways.All(w => w.IsEverythingLoaded), variables, areExposed);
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
				if (Array.TrueForAll(values, v => Extend(terms.Truncate(v, narrow), width, false) == v))
				{
					return (narrow, false);
				}
				if (narrow > 1 && Array.TrueForAll(values, v => Extend(terms.Truncate(v, narrow), width, true) == v))
				{
					return (narrow, true);
				}
			}
		}
		return (width, false);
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
			if (reference.Kind is TermKind.Load && FindGeneral(reference, (w, t) => w.IsNonNull(t)) is { } general)
			{
				result.Add(general);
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
		return [.. ways[0].Conditions.Select(c => FindGeneral(c, (w, t) => w.Holds(t))).OfType<Term>().Distinct().OrderBy(t => t.Id)];
	}

	/// <summary>
	/// Says something about the first way in terms of the block, if it is true for every way then.
	/// </summary>
	/// <remarks>
	/// It can be about a value that has the same term everywhere, about one that is a parameter, or about one in memory.
	/// </remarks>
	/// <param name="fact">What holds on the first way.</param>
	/// <param name="holds">Whether it holds on a way.</param>
	/// <returns>The term, or null if there is none.</returns>
	private Term? FindGeneral(Term fact, Func<BlockWay, Term, bool> holds)
	{
		if (context.IsPortable(fact))
		{
			return ways.All(w => holds(w, fact)) ? fact : null;
		}
		Term memory = terms.Memory(block, 0);
		Dictionary<Term, Term> replacements = [];
		AddMemories(fact);
		if (Check(terms.Substitute(fact, replacements)) is { } inMemory)
		{
			return inMemory;
		}
		foreach ((BlockParameter parameter, Term[] values) in parameters)
		{
			if (!values[0].IsConstant)
			{
				replacements.TryAdd(values[0], parameter.Symbol);
			}
		}
		return Check(terms.Substitute(fact, replacements));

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
