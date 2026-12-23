using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// Chooses the local that holds each parameter of a block.
/// </summary>
/// <remarks>
/// <para>
/// A value that goes unchanged from block to block should stay in one local. So the parameter that is passed and the one that gets it
/// share a local, if that is possible: two parameters of the same block have different values at the same time and never share one.
/// Parameters of different blocks can always share, because nothing outside of a block looks at its parameters.
/// </para>
/// <para>
/// Loops come first, because a variable of a loop that changes its place in each round is what looks strangest.
/// </para>
/// </remarks>
internal sealed class ParameterLocals
{
	private readonly LiftedMethod method;
	private readonly Dictionary<Term, Group> groups = [];
	private readonly Dictionary<Group, ValueLocal> locals = [];

	/// <summary>
	/// Chooses the locals.
	/// </summary>
	/// <param name="model">The model of the game.</param>
	/// <param name="method">The method.</param>
	/// <param name="allocator">Creates the locals.</param>
	/// <param name="handlers">The <c>try</c> blocks of the method, or null if there are none.</param>
	/// <param name="casts">Better types for some parameters, see <see cref="CastTypes"/>.</param>
	public ParameterLocals(ManagedModel model, LiftedMethod method, LocalAllocator allocator, HandlerPlan? handlers = null, IReadOnlyDictionary<Term, ManagedType>? casts = null)
	{
		this.method = method;
		HashSet<Term> live = ParameterLiveness.Find(method.Blocks, handlers?.Shared.SelectMany(s => s));
		if (live.Count == 0)
		{
			return;
		}
		ParameterTypes types = new(model, method, live, casts is null || handlers is null ? casts ?? handlers?.Types : casts.Concat(handlers.Types).DistinctBy(p => p.Key).ToDictionary());
		foreach (LiftedBlock block in method.Blocks)
		{
			foreach (Term parameter in block.Parameters.Where(live.Contains))
			{
				groups.Add(parameter, new Group(types[parameter], block.Index, parameter));
			}
			if (block.Exception is { } exception && live.Contains(exception))
			{
				groups.Add(exception, new Group(handlers?.Types.GetValueOrDefault(exception) ?? model.ExceptionType, block.Index, exception));
			}
		}
		foreach (ImmutableArray<Term> parameters in handlers?.Shared ?? [])
		{
			Share(parameters);
		}
		(LiftedBlock Source, BlockEdge Edge)[] edges = [.. method.Blocks.SelectMany(b => b.Exit.Edges.Select(e => (b, e))).OrderBy(p => p.e.Target > p.b.Index)];
		foreach ((LiftedBlock _, BlockEdge edge) in edges)
		{
			for (int i = 0; i < edge.Arguments.Length; i++)
			{
				if (groups.TryGetValue(edge.Arguments[i], out Group? source) && groups.TryGetValue(method.Blocks[edge.Target].Parameters[i], out Group? target))
				{
					Join(source, target);
				}
			}
		}
		foreach (LiftedBlock block in method.Blocks)
		{
			JoinByValue(block);
		}
		foreach (Term parameter in method.Blocks.SelectMany(GetSymbols))
		{
			if (groups.TryGetValue(parameter, out Group? group) && !locals.ContainsKey(group))
			{
				locals.Add(group, allocator.Add(group.Type));
			}
		}
	}

	/// <summary>
	/// The parameters of a block that something depends on, with their locals.
	/// </summary>
	public IEnumerable<(Term Parameter, ValueLocal Local)> GetParameters(LiftedBlock block)
	{
		return GetSymbols(block).Where(groups.ContainsKey).Select(p => (p, locals[groups[p]]));
	}

	/// <summary>
	/// The numbers of the locals that a handler reads if the block throws.
	/// </summary>
	public ImmutableHashSet<int> GetHandlerLocals(LiftedBlock block)
	{
		return block.Handler is { } edge ? [.. GetParameters(method.Blocks[edge.Target]).Select(p => p.Local.Index)] : [];
	}

	/// <summary>
	/// The values that a block gets when it starts.
	/// </summary>
	private static IEnumerable<Term> GetSymbols(LiftedBlock block)
	{
		return block.Exception is { } exception ? block.Parameters.Append(exception) : block.Parameters;
	}

	/// <summary>
	/// What the locals have to hold at the end of an edge.
	/// </summary>
	public ImmutableArray<(ValueLocal Local, Term Value)> GetMoves(BlockEdge edge)
	{
		ImmutableArray<Term> parameters = method.Blocks[edge.Target].Parameters;
		return [.. Enumerable.Range(0, parameters.Length).Where(i => groups.ContainsKey(parameters[i])).Select(i => (locals[groups[parameters[i]]], edge.Arguments[i]))];
	}

	/// <summary>
	/// Lets parameters share a local that get the same new value on different ways out of a block.
	/// </summary>
	private void JoinByValue(LiftedBlock block)
	{
		Dictionary<Term, Term> known = [];
		foreach (BlockEdge edge in block.Exit.Edges)
		{
			for (int i = 0; i < edge.Arguments.Length; i++)
			{
				Term value = edge.Arguments[i];
				Term parameter = method.Blocks[edge.Target].Parameters[i];
				if (!value.IsConstant && groups.TryGetValue(parameter, out Group? group) && !known.TryAdd(value, parameter))
				{
					Join(groups[known[value]], group);
				}
			}
		}
	}

	/// <summary>
	/// Puts parameters of different blocks into one local, whatever their types say.
	/// </summary>
	private void Share(ImmutableArray<Term> parameters)
	{
		Group group = groups[parameters[0]];
		foreach (Term parameter in parameters.Skip(1))
		{
			Group other = groups[parameter];
			group.Blocks.UnionWith(other.Blocks);
			group.Parameters.AddRange(other.Parameters);
			foreach (Term member in other.Parameters)
			{
				groups[member] = group;
			}
		}
	}

	private void Join(Group a, Group b)
	{
		if (a == b || a.Type != b.Type || a.Blocks.Overlaps(b.Blocks))
		{
			return;
		}
		a.Blocks.UnionWith(b.Blocks);
		a.Parameters.AddRange(b.Parameters);
		foreach (Term parameter in b.Parameters)
		{
			groups[parameter] = a;
		}
	}

	/// <summary>
	/// Parameters that share a local.
	/// </summary>
	private sealed class Group
	{
		public ManagedType Type { get; }

		public HashSet<int> Blocks { get; }

		public List<Term> Parameters { get; }

		public Group(ManagedType type, int block, Term parameter)
		{
			Type = type;
			Blocks = [block];
			Parameters = [parameter];
		}
	}
}
