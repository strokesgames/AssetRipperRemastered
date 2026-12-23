using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;

/// <summary>
/// The <c>try</c> blocks of a body, and the rules about how control may enter and leave them.
/// </summary>
/// <remarks>
/// <para>
/// Handlers with the same block belong together: the first one that wants an exception gets it. Every block has a number behind those of
/// the instructions, which stands for the moment when an exception arrives there and no handler has been asked yet.
/// </para>
/// <para>
/// The runtime does not execute a body that breaks one of the rules, so it proves nothing if everything else is right.
/// </para>
/// </remarks>
internal sealed class IlRegions
{
	private readonly ImmutableArray<ImmutableArray<IlPart>> places;
	private readonly int instructionCount;

	/// <summary>
	/// The blocks. Those inside of others come later.
	/// </summary>
	public ImmutableArray<IlRegion> All { get; }

	/// <param name="body">The body.</param>
	/// <param name="findIndex">Gives the index of the instruction at a label, which can be the one behind the last instruction.</param>
	/// <exception cref="IlEvaluationException">The blocks are not nested in the right way.</exception>
	public IlRegions(CilMethodBody body, Func<ICilLabel?, int> findIndex)
	{
		instructionCount = body.Instructions.Count;
		List<(int Start, int End, List<IlClause> Clauses)> found = [];
		foreach (CilExceptionHandler handler in body.ExceptionHandlers)
		{
			int start = findIndex(handler.TryStart);
			int end = findIndex(handler.TryEnd);
			IlClause clause = new(handler.HandlerType switch
			{
				CilExceptionHandlerType.Exception => IlClauseKind.Catch,
				CilExceptionHandlerType.Finally => IlClauseKind.Finally,
				CilExceptionHandlerType.Fault => IlClauseKind.Fault,
				_ => throw IlEvaluationException.Unknown("exception filter"),
			}, findIndex(handler.HandlerStart), findIndex(handler.HandlerEnd), handler.ExceptionType);
			if (clause.Kind is IlClauseKind.Catch != clause.Type is not null)
			{
				throw IlEvaluationException.Invalid("a handler without a type");
			}
			int known = found.FindIndex(r => r.Start == start && r.End == end);
			if (known >= 0 && clause.Kind is IlClauseKind.Catch && found[known].Clauses[^1].Kind is IlClauseKind.Catch)
			{
				found[known].Clauses.Add(clause);
			}
			else if (known >= 0)
			{
				throw IlEvaluationException.Invalid("a block with handlers that do not go together");
			}
			else
			{
				found.Add((start, end, [clause]));
			}
		}
		for (int i = 0; i < found.Count; i++)
		{
			foreach ((int start, int end, _) in found.Skip(i + 1))
			{
				// The runtime takes the first entry that fits.
				bool isInside = (start >= found[i].Start && end <= found[i].End) || found[i].Clauses.Any(c => start >= c.Start && end <= c.End);
				if (isInside)
				{
					throw IlEvaluationException.Invalid("an inner block behind the one around it");
				}
			}
		}
		// The table has the inner blocks first, and the numbers go from the outside to the inside.
		found.Sort((a, b) => a.Start != b.Start ? a.Start.CompareTo(b.Start) : b.End.CompareTo(a.End));
		All = [.. found.Select(r => new IlRegion(r.Start, r.End, [.. r.Clauses]))];
		places = CreatePlaces();
	}

	/// <summary>
	/// The number that stands for an exception that arrives at a block.
	/// </summary>
	public int GetDispatch(int region)
	{
		return instructionCount + region;
	}

	/// <summary>
	/// The block whose dispatch a number stands for, or null if it is an instruction.
	/// </summary>
	public int? FindDispatch(int index)
	{
		return index >= instructionCount && index < instructionCount + All.Length ? index - instructionCount : null;
	}

	/// <summary>
	/// The blocks and handlers around an instruction, from the outside to the inside. A dispatch is outside of its block.
	/// </summary>
	public ImmutableArray<IlPart> GetPlace(int index)
	{
		return FindDispatch(index) is { } region ? GetOuterPlace(region) : places[index];
	}

	/// <summary>
	/// The blocks and handlers around a block.
	/// </summary>
	public ImmutableArray<IlPart> GetOuterPlace(int region)
	{
		ImmutableArray<IlPart> place = places[All[region].Start];
		return place[..place.IndexOf(new IlPart(region, IlPart.Block))];
	}

	/// <summary>
	/// The clause that a part is.
	/// </summary>
	public IlClause GetClause(IlPart part)
	{
		return All[part.Region].Clauses[part.Clause];
	}

	/// <summary>
	/// Describes a way that control must not take from one instruction to another, or returns null.
	/// </summary>
	/// <param name="source">The instruction from which control comes.</param>
	/// <param name="target">The instruction that comes next. It may be the one behind the end.</param>
	/// <param name="isLeave">Whether the first one is a <c>leave</c>.</param>
	public string? FindProblem(int source, int target, bool isLeave)
	{
		if (target >= instructionCount)
		{
			return $"control goes on behind the last instruction from {source}";
		}
		ImmutableArray<IlPart> from = places[source];
		ImmutableArray<IlPart> to = places[target];
		int common = GetCommonLength(from, to);
		if (Enumerable.Range(common, to.Length - common).Any(i => !to[i].IsBlock || All[to[i].Region].Start != target))
		{
			return $"control enters the middle of a block or a handler from {source}";
		}
		if (common < from.Length && (!isLeave || from.Skip(common).Any(p => !p.IsBlock && GetClause(p).Kind is not IlClauseKind.Catch)))
		{
			return $"control leaves a block or a handler at {source} in a way that is not allowed";
		}
		return null;
	}

	/// <summary>
	/// The number of blocks and handlers from the outside that two places have in common.
	/// </summary>
	public static int GetCommonLength(ImmutableArray<IlPart> a, ImmutableArray<IlPart> b)
	{
		int length = 0;
		while (length < a.Length && length < b.Length && a[length] == b[length])
		{
			length++;
		}
		return length;
	}

	private ImmutableArray<ImmutableArray<IlPart>> CreatePlaces()
	{
		List<(IlPart Part, int Start, int End)> parts = [];
		for (int i = 0; i < All.Length; i++)
		{
			parts.Add((new IlPart(i, IlPart.Block), All[i].Start, All[i].End));
			parts.AddRange(All[i].Clauses.Select((c, j) => (new IlPart(i, j), c.Start, c.End)));
		}
		foreach ((IlPart part, int start, int end) in parts)
		{
			if (start < 0 || start >= end || end > instructionCount)
			{
				throw IlEvaluationException.Invalid("an empty block or handler");
			}
			foreach ((IlPart other, int otherStart, int otherEnd) in parts)
			{
				bool isApart = end <= otherStart || otherEnd <= start;
				bool isNested = (start >= otherStart && end <= otherEnd) || (otherStart >= start && otherEnd <= end);
				if (part != other && !isApart && (!isNested || part.Region == other.Region || (start == otherStart && end == otherEnd)))
				{
					throw IlEvaluationException.Invalid("blocks or handlers that overlap");
				}
			}
		}
		for (int i = 0; i < All.Length; i++)
		{
			// A handler is wherever its block is.
			foreach ((IlPart part, int start, int end) in parts.Where(p => p.Part.Region != i))
			{
				if (All[i].Clauses.Any(c => (c.Start >= start && c.End <= end) != (All[i].Start >= start && All[i].End <= end)))
				{
					throw IlEvaluationException.Invalid("a handler that is not next to its block");
				}
			}
		}
		// The larger one is outside.
		parts.Sort((a, b) => (b.End - b.Start).CompareTo(a.End - a.Start));
		return [.. Enumerable.Range(0, instructionCount).Select(i => parts.Where(p => p.Start <= i && i < p.End).Select(p => p.Part).ToImmutableArray())];
	}
}
