using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Handlers;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// Adds the table of the <c>try</c> blocks to a body whose instructions are written, and connects them with the machine code.
/// </summary>
internal sealed class HandlerWriter
{
	private readonly HandlerPlan plan;
	private readonly Dictionary<IlPart, (int Start, int End)> ranges = [];

	/// <param name="plan">The plan of the <c>try</c> blocks.</param>
	/// <param name="order">The blocks in the order in which they are written.</param>
	/// <param name="starts">For each block, the index of its first instruction.</param>
	/// <param name="count">The number of instructions.</param>
	public HandlerWriter(HandlerPlan plan, ImmutableArray<int> order, int[] starts, int count)
	{
		this.plan = plan;
		for (int i = 0; i < order.Length; i++)
		{
			int end = i + 1 < order.Length ? starts[order[i + 1]] : count;
			foreach (IlPart part in plan.Places[order[i]])
			{
				// The blocks of a part are next to each other.
				ranges[part] = ranges.TryGetValue(part, out (int Start, int End) range) ? (range.Start, end) : (starts[order[i]], end);
			}
		}
	}

	/// <summary>
	/// Adds the table.
	/// </summary>
	public void AddTable(CilMethodBody body)
	{
		// The label behind the last instruction needs the sizes of all others.
		body.Instructions.CalculateOffsets();
		// The inner blocks have to come first.
		foreach (int region in GetNumbers().OrderByDescending(p => p.Value).Select(p => p.Key))
		{
			(int start, int end) = ranges[new IlPart(region, IlPart.Block)];
			for (int i = 0; i < plan.Regions[region].Clauses.Length; i++)
			{
				(int handlerStart, int handlerEnd) = ranges[new IlPart(region, i)];
				CilExceptionHandler handler = new();
				handler.HandlerType = plan.Regions[region].Clauses[i].Type is null ? CilExceptionHandlerType.Finally : CilExceptionHandlerType.Exception;
				handler.ExceptionType = plan.Regions[region].Clauses[i].Type is { } type ? MemberReferences.GetOperand(type) : null;
				handler.TryStart = GetLabel(start);
				handler.TryEnd = GetLabel(end);
				handler.HandlerStart = GetLabel(handlerStart);
				handler.HandlerEnd = GetLabel(handlerEnd);
				body.ExceptionHandlers.Add(handler);
			}
		}

		ICilLabel GetLabel(int index)
		{
			return index < body.Instructions.Count ? new CilInstructionLabel(body.Instructions[index]) : body.Instructions.EndLabel;
		}
	}

	/// <summary>
	/// The places where an exception arrives at a <c>try</c> block and the machine code starts its handler.
	/// </summary>
	/// <param name="blocks">The plans of the blocks.</param>
	/// <param name="terms">The factory of the method.</param>
	/// <param name="count">The number of instructions.</param>
	public IEnumerable<CutPoint> GetArrivals(ImmutableArray<PlannedBlock> blocks, TermFactory terms, int count)
	{
		foreach ((int region, int number) in GetNumbers())
		{
			int handler = plan.Regions[region].Handler;
			ImmutableArray<IlPart> place = plan.Places[plan.Regions[region].Clauses[0].Entry];
			yield return new CutPoint(handler, count + number, blocks[handler].Locals) { Handlers = GetOpenHandlers(place[..^1], handler) };
			foreach (EqualHandler other in plan.Regions[region].Others)
			{
				yield return new CutPoint(other.Handler, count + number, Translate(blocks[handler], other, terms)) { Handlers = GetOpenHandlers(place[..^1], other.Handler) };
			}
		}
	}

	/// <summary>
	/// What the locals of a handler hold, in the terms of another one that does the same.
	/// </summary>
	private static ImmutableArray<LocalBinding> Translate(PlannedBlock handler, EqualHandler other, TermFactory terms)
	{
		Dictionary<Term, Term> values = [];
		HashSet<Term> unknown = [];
		for (int i = 0; i < other.Values.Length; i++)
		{
			if (other.Values[i] is { } value)
			{
				values.Add(handler.Block.Parameters[i], value);
			}
			else
			{
				unknown.Add(handler.Block.Parameters[i]);
			}
		}
		return [.. handler.Locals.Where(l => !unknown.Contains(l.Value.Kind is TermKind.ZeroExtend ? l.Value.Arguments[0] : l.Value)).Select(l => l with { Value = terms.Substitute(l.Value, values) })];
	}

	/// <summary>
	/// The handlers that run at the start of a block.
	/// </summary>
	/// <param name="block">The number of the block, both in the plan and in the machine code.</param>
	public ImmutableArray<OpenHandler> GetOpenHandlers(int block)
	{
		return GetOpenHandlers(plan.Places[block], block);
	}

	private ImmutableArray<OpenHandler> GetOpenHandlers(ImmutableArray<IlPart> place, int block)
	{
		Dictionary<int, int> numbers = GetNumbers();
		IlPart[] open = [.. place.Where(p => !p.IsBlock)];
		return [.. open.Select((p, i) => new OpenHandler(numbers[p.Region], p.Clause, i == open.Length - 1 ? plan.Exceptions.GetValueOrDefault(block) : null))];
	}

	/// <summary>
	/// The numbers that the <c>try</c> blocks have in <see cref="IlRegions"/>.
	/// </summary>
	private Dictionary<int, int> GetNumbers()
	{
		return Enumerable.Range(0, plan.Regions.Length)
			.OrderBy(r => ranges[new IlPart(r, IlPart.Block)].Start)
			.ThenByDescending(r => ranges[new IlPart(r, IlPart.Block)].End)
			.Select((r, i) => (Region: r, Number: i))
			.ToDictionary(p => p.Region, p => p.Number);
	}
}
