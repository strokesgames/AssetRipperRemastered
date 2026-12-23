using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// Reduces what is known at the start of each block to what the block needs, and gives the parameters their final numbers.
/// </summary>
internal sealed class FinalParameters
{
	private readonly LiftingContext context;
	private readonly TermFactory terms;
	private readonly ImmutableArray<FlowBlock> blocks;
	private readonly ParameterDemand demand;
	private readonly HashSet<(Term Symbol, int Low)> notBits = [];

	/// <summary>
	/// Prepares a method.
	/// </summary>
	/// <param name="context">The method.</param>
	/// <param name="blocks">Its blocks in their final order.</param>
	public FinalParameters(LiftingContext context, ImmutableArray<FlowBlock> blocks)
	{
		this.context = context;
		this.blocks = blocks;
		terms = context.Terms;
		demand = new ParameterDemand(terms, blocks);
		FindBits();
	}

	/// <summary>
	/// What a block other than the first one starts with.
	/// </summary>
	/// <param name="index">The position of the block.</param>
	public BlockEntry Create(int index)
	{
		BlockEntry entry = blocks[index].Entry!;
		List<BlockParameter> parameters = [];
		Dictionary<Term, Term> whole = [];
		Dictionary<Term, KnownPart[]> divided = [];
		foreach (BlockParameter parameter in entry.Parameters)
		{
			List<KnownPart> pieces = [];
			foreach ((int low, int width) in demand.GetParts(parameter))
			{
				bool isWhole = width == parameter.Symbol.Width;
				bool isBit = width == 8 && !notBits.Contains((parameter.Symbol, low));
				ManagedType? type = isWhole && !isBit ? parameter.Symbol.Type : FindType(blocks[index], parameter, low, isBit ? 1 : width);
				Term symbol = terms.Symbol(index, parameters.Count, isBit ? 1 : width, type);
				parameters.Add(new BlockParameter(symbol, parameter.Source, low, parameter.HasTypeConflict));
				Term value = terms.ZeroExtend(symbol, width);
				if (isWhole)
				{
					whole.Add(parameter.Symbol, value);
				}
				else
				{
					pieces.Add(new KnownPart(parameter.Source, low, value));
				}
			}
			divided.Add(parameter.Symbol, [.. pieces]);
		}
		List<BlockParameter> tested = [];
		foreach (BlockParameter parameter in entry.Parameters.Where(demand.IsOnlyTested))
		{
			Term symbol = terms.Symbol(index, parameters.Count + tested.Count, parameter.Symbol.Width, parameter.Symbol.Type);
			tested.Add(parameter with { Symbol = symbol });
			whole.Add(parameter.Symbol, symbol);
		}
		Dictionary<Term, Term> replacements = new(whole);
		replacements.Add(terms.Memory(blocks[index].Number, 0), terms.Memory(index, 0));
		Dictionary<Term, bool> complete = [];
		Dictionary<Term, bool> partly = [];
		// Of a place that follows from a parameter, the block needs only what it needs of the parameter.
		Dictionary<Term, Term> incomplete = new(replacements);
		foreach (BlockParameter parameter in entry.Parameters)
		{
			if (divided[parameter.Symbol] is { Length: > 0 } pieces)
			{
				incomplete.Add(parameter.Symbol, BlockEntry.GetValue(context, parameter.Source, pieces, parameter.Symbol.Width));
			}
		}
		List<KnownPart> parts = [];
		foreach (KnownPart part in entry.Parts)
		{
			if (FindParameter(part.Value) is not { } symbol)
			{
				// It can still follow from a parameter, but nobody uses the place if nobody needs that.
				if (IsComplete(part.Value))
				{
					parts.Add(part with { Value = terms.Substitute(part.Value, replacements) });
				}
				else if (CanKeep(part.Value, incomplete, partly) && FindDefined(terms.Substitute(part.Value, incomplete)) is { } value)
				{
					parts.Add(part with { Value = value });
				}
			}
			else if (whole.Count > 0 && whole.ContainsKey(symbol))
			{
				parts.Add(part with { Value = terms.Substitute(part.Value, whole) });
			}
			else
			{
				parts.AddRange(divided[symbol].Select(p => p with { Location = part.Location }));
			}
		}
		// A later block can need only one of the two compared numbers, and the flags are the place where it finds it.
		bool hasFlags = parts.Any(p => p.Location.Kind is StateLocationKind.Flag);
		ImmutableArray<Term> nonNull = [.. entry.NonNull.Where(IsComplete).Select(t => terms.Substitute(t, replacements)).Distinct().OrderBy(t => t.Id)];
		ImmutableArray<Term> conditions = [.. entry.Conditions.Where(IsComplete).Select(t => terms.Substitute(t, replacements)).Where(t => !t.IsConstant).Distinct().OrderBy(t => t.Id)];
		ImmutableArray<Term> zeros = [.. entry.Zeros.Where(IsComplete).Select(t => terms.Substitute(t, replacements)).Where(t => !t.IsConstant).Distinct().OrderBy(t => t.Id)];
		return entry with { Parameters = [.. parameters], Parts = [.. parts], Flags = hasFlags ? entry.Flags : ComparisonFlags.None, NonNull = nonNull, Conditions = conditions, Zeros = zeros, Tested = [.. tested] };

		bool IsComplete(Term term)
		{
			return CanKeep(term, replacements, complete);
		}

		// Terms share their parts, so it matters to look at each of them only once.
		bool CanKeep(Term term, Dictionary<Term, Term> known, Dictionary<Term, bool> results)
		{
			if (!results.TryGetValue(term, out bool result))
			{
				result = context.IsPortable(term) || known.ContainsKey(term);
				if (!result && term.Kind is not TermKind.Symbol && !term.Arguments.IsEmpty)
				{
					result = true;
					for (int i = 0; result && i < term.Arguments.Length; i++)
					{
						result = CanKeep(term.Arguments[i], known, results);
					}
				}
				results.Add(term, result);
			}
			return result;
		}
	}

	/// <summary>
	/// The lower bits of a value as far as they do not depend on anything undefined, or null if there are none. Every way into the block is
	/// checked for exactly these.
	/// </summary>
	private Term? FindDefined(Term value)
	{
		for (int width = value.Width; width >= 8; width /= 2)
		{
			Term low = terms.Truncate(value, width);
			if (!low.Contains(TermContents.Undefined))
			{
				return low;
			}
		}
		return null;
	}

	/// <summary>
	/// The parameter that the value of a place is made of, or null if it is the same on every way.
	/// </summary>
	private static Term? FindParameter(Term value)
	{
		while (value.Kind is TermKind.ZeroExtend or TermKind.SignExtend)
		{
			value = value.Arguments[0];
		}
		return value.Kind is TermKind.Symbol ? value : null;
	}

	private ManagedType? FindType(FlowBlock block, BlockParameter parameter, int low, int width)
	{
		ManagedType? type = null;
		foreach ((_, Term argument) in GetArguments(block, parameter, low, width))
		{
			if (ValueTypes.Find(context.Services.Model, argument) is { } own)
			{
				if (type is not null && type != own)
				{
					return null;
				}
				type = own;
			}
		}
		return type;
	}

	/// <summary>
	/// The values of some bits of a parameter on all ways into a block, each with the block it comes from.
	/// </summary>
	private IEnumerable<(FlowBlock Source, Term Argument)> GetArguments(FlowBlock block, BlockParameter parameter, int low, int width)
	{
		foreach (FlowBlock source in blocks)
		{
			foreach (FlowEdge edge in source.Flow.AllEdges)
			{
				if (edge.Target == block.Address)
				{
					yield return (source, terms.Extract(parameter.GetArgument(terms, edge.State), low, width));
				}
			}
		}
	}

	/// <summary>
	/// Finds the bytes that can be anything else than 0 or 1. All others are taken for a <see cref="bool"/>, which has one bit.
	/// </summary>
	private void FindBits()
	{
		List<(FlowBlock Block, BlockParameter Parameter, int Low)> bytes = [];
		foreach (FlowBlock block in blocks.Where(b => b.Entry is not null))
		{
			foreach (BlockParameter parameter in block.Entry!.Parameters)
			{
				bytes.AddRange(demand.GetParts(parameter).Where(p => p.Width == 8).Select(p => (block, parameter, p.Low)));
			}
		}
		HashSet<(Term, int)> known = [.. bytes.Select(b => (b.Parameter.Symbol, b.Low))];
		bool hasChanged = true;
		while (hasChanged)
		{
			hasChanged = false;
			foreach ((FlowBlock block, BlockParameter parameter, int low) in bytes)
			{
				if (!notBits.Contains((parameter.Symbol, low)) && !GetArguments(block, parameter, low, 8).All(a => IsBit(a.Argument, known)))
				{
					notBits.Add((parameter.Symbol, low));
					hasChanged = true;
				}
			}
		}
	}

	private bool IsBit(Term value, HashSet<(Term, int)> known)
	{
		(Term, int) source = value.Kind is TermKind.Extract ? (value.Arguments[0], (int)value.Value) : (value, 0);
		return TermFacts.GetUnsignedWidth(value) == 1 || (known.Contains(source) && !notBits.Contains(source));
	}
}
