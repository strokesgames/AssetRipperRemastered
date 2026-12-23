using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// Finds out which parameters the blocks of a method really need, and which of their bits.
/// </summary>
/// <remarks>
/// <see cref="BlockDiscovery"/> makes a parameter of everything that differs between the ways into a block, although most registers are
/// not used again. Needed is what an effect, a condition or a result uses, and what another needed parameter gets from it.
/// </remarks>
internal sealed class ParameterDemand
{
	private readonly TermFactory terms;
	private readonly ImmutableArray<FlowBlock> blocks;
	private readonly Dictionary<Term, List<(int Low, int High)>> ranges = [];
	private readonly HashSet<Term> tested = [];
	private readonly HashSet<(int Block, Term Term)> visited = [];
	private readonly Stack<(FlowBlock Block, Term Term)> pending = [];

	public ParameterDemand(TermFactory terms, ImmutableArray<FlowBlock> blocks)
	{
		this.terms = terms;
		this.blocks = blocks;
		foreach (FlowBlock block in blocks)
		{
			foreach (Effect effect in block.Evaluator.Effects)
			{
				foreach (Term argument in effect.Arguments)
				{
					pending.Push((block, argument));
				}
			}
			if (block.Flow.Value is { } value)
			{
				pending.Push((block, value));
			}
		}
		while (pending.TryPop(out (FlowBlock Block, Term Term) next))
		{
			Visit(next.Block, next.Term);
		}
		FindTested();
	}

	/// <summary>
	/// Whether nobody needs the value of a parameter, but a block can only be followed with what is known about it.
	/// </summary>
	public bool IsOnlyTested(BlockParameter parameter)
	{
		return tested.Contains(parameter.Symbol);
	}

	/// <summary>
	/// The parts of a parameter that are needed, from the lowest bit up. Each has a size that a number can have. It is empty if nobody
	/// needs the parameter, and one part with the width of the parameter if somebody needs it as a whole.
	/// </summary>
	public ImmutableArray<(int Low, int Width)> GetParts(BlockParameter parameter)
	{
		if (!ranges.TryGetValue(parameter.Symbol, out List<(int Low, int High)>? needed))
		{
			return [];
		}
		int width = parameter.Symbol.Width;
		List<(int Low, int High)> parts = [];
		foreach ((int low, int high) in needed.Order())
		{
			(int Low, int High) part = Round(low, high, width);
			while (parts.Count > 0 && parts[^1].High > part.Low)
			{
				part = Round(int.Min(parts[^1].Low, part.Low), int.Max(parts[^1].High, part.High), width);
				parts.RemoveAt(parts.Count - 1);
			}
			parts.Add(part);
		}
		return [.. parts.Select(p => (p.Low, p.High - p.Low))];
	}

	/// <summary>
	/// The smallest number of 8, 16, 32 or 64 bits in its natural place that contains some bits.
	/// </summary>
	private static (int Low, int High) Round(int low, int high, int width)
	{
		for (int size = 8; size < width; size *= 2)
		{
			int start = low / size * size;
			if (high <= start + size)
			{
				return (start, start + size);
			}
		}
		return (0, width);
	}

	private void Visit(FlowBlock block, Term term)
	{
		if (!visited.Add((block.Number, term)))
		{
			return;
		}
		if (term.Kind is TermKind.Symbol)
		{
			Need(block, term, 0, term.Width);
		}
		else if (term.Kind is TermKind.Extract && term.Arguments[0].Kind is TermKind.Symbol)
		{
			Need(block, term.Arguments[0], (int)term.Value, term.Width);
		}
		else
		{
			foreach (Term argument in term.Arguments)
			{
				pending.Push((block, argument));
			}
		}
	}

	private void FindTested()
	{
		visited.Clear();
		foreach (FlowBlock block in blocks)
		{
			foreach (Term term in block.Evaluator.Decided)
			{
				pending.Push((block, term));
			}
		}
		while (pending.TryPop(out (FlowBlock Block, Term Term) next))
		{
			(FlowBlock block, Term term) = next;
			if (!visited.Add((block.Number, term)))
			{
				continue;
			}
			if (term.Kind is TermKind.Symbol)
			{
				if (!CaughtException.IsCaught(term) && !ranges.ContainsKey(term) && tested.Add(term))
				{
					PushArguments(block, term, 0, term.Width);
				}
				continue;
			}
			foreach (Term argument in term.Arguments)
			{
				pending.Push((block, argument));
			}
		}
	}

	private void Need(FlowBlock block, Term symbol, int low, int width)
	{
		if (CaughtException.IsCaught(symbol))
		{
			// The runtime gives it to the block, and no other block does.
			return;
		}
		if (!ranges.TryGetValue(symbol, out List<(int Low, int High)>? known))
		{
			known = [];
			ranges.Add(symbol, known);
		}
		if (known.Any(r => r.Low <= low && low + width <= r.High))
		{
			return;
		}
		known.Add((low, low + width));
		PushArguments(block, symbol, low, width);
	}

	/// <summary>
	/// Goes on with the values that some bits of a parameter have on all ways into its block.
	/// </summary>
	private void PushArguments(FlowBlock block, Term symbol, int low, int width)
	{
		BlockParameter parameter = block.Entry!.Parameters.First(p => p.Symbol == symbol);
		foreach (FlowBlock source in blocks)
		{
			foreach (FlowEdge edge in source.Flow.AllEdges)
			{
				if (edge.Target == block.Address)
				{
					pending.Push((source, terms.Extract(parameter.GetArgument(terms, edge.State), low, width)));
				}
			}
		}
	}
}
