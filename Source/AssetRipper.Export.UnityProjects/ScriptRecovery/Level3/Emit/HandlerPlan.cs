using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// Where the <c>try</c> blocks and handlers of a body are, and what a method looks like whose blocks are divided among them.
/// </summary>
/// <param name="Regions">The <c>try</c> blocks.</param>
/// <param name="Places">For each block, the <c>try</c> blocks and handlers around it, from the outside to the inside.</param>
/// <param name="Shared">
/// Parameters of different blocks that have to be in the same local, because a handler looks for a value there whichever block has thrown.
/// </param>
/// <param name="Names">What the parameters stand for that the blocks of the machine code do not have.</param>
/// <param name="Exceptions">For some blocks of the machine code, the value that is the exception of the innermost handler around it.</param>
/// <param name="Types">The types of values that hold nothing but an exception which a handler has caught by its type.</param>
internal sealed record HandlerPlan(ImmutableArray<PlannedRegion> Regions, ImmutableArray<ImmutableArray<IlPart>> Places, ImmutableArray<ImmutableArray<Term>> Shared,
	Dictionary<Term, Term> Names, IReadOnlyDictionary<int, Term> Exceptions, IReadOnlyDictionary<Term, ManagedType> Types)
{
	/// <summary>
	/// Whether a block is only there to connect the handlers with the blocks that need them.
	/// </summary>
	public bool IsDispatch(int block)
	{
		return Regions.Any(r => r.Handler == block);
	}

	/// <summary>
	/// The handler that starts with a block, or null.
	/// </summary>
	public PlannedClause? FindClause(int block)
	{
		return Regions.SelectMany(r => r.Clauses).FirstOrDefault(c => c.Entry == block);
	}

	/// <summary>
	/// Whether a part of the method is a <c>finally</c> block.
	/// </summary>
	public bool IsFinally(IlPart part)
	{
		return !part.IsBlock && Regions[part.Region].Clauses[part.Clause].Type is null;
	}

	/// <summary>
	/// Whether control leaves a <c>try</c> block or a handler on the way from one block to another.
	/// </summary>
	public bool Leaves(int source, int target)
	{
		return IlRegions.GetCommonLength(Places[source], Places[target]) < Places[source].Length;
	}

	/// <summary>
	/// The places where the body is compared with the machine code, in the terms of the machine code. There are none in a <c>finally</c>
	/// block, because it stands for several copies there.
	/// </summary>
	public ImmutableArray<PlannedClaim> Restore(TermFactory terms, ImmutableArray<PlannedClaim> claims)
	{
		return [.. claims.Where(c => !Places[c.Place].Any(IsFinally)).Select(c => c with { Locals = Restore(terms, c.Locals) })];
	}

	/// <summary>
	/// What locals hold, in the terms of the machine code.
	/// </summary>
	public ImmutableArray<LocalBinding> Restore(TermFactory terms, ImmutableArray<LocalBinding> locals)
	{
		return Names.Count == 0 ? locals : [.. locals.Select(l => l with { Value = terms.Substitute(l.Value, Names) })];
	}

	/// <summary>
	/// The blocks in the order in which they are written. Each <c>try</c> block is in one piece, with its handlers behind it.
	/// </summary>
	/// <param name="order">The blocks that are to be written, in the order that they would have without handlers.</param>
	public ImmutableArray<int> Arrange(ImmutableArray<int> order)
	{
		List<int> result = [];
		HashSet<int> written = [];
		Write([]);
		return [.. result];

		void Write(ImmutableArray<IlPart> place)
		{
			foreach (int block in order)
			{
				ImmutableArray<IlPart> own = Places[block];
				if (written.Contains(block) || own.Length < place.Length || !own.AsSpan()[..place.Length].SequenceEqual(place.AsSpan()))
				{
					continue;
				}
				if (own.Length == place.Length)
				{
					written.Add(block);
					result.Add(block);
					continue;
				}
				int region = own[place.Length].Region;
				Write(place.Add(new IlPart(region, IlPart.Block)));
				for (int i = 0; i < Regions[region].Clauses.Length; i++)
				{
					Write(place.Add(new IlPart(region, i)));
				}
			}
		}
	}
}
