using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;

/// <summary>
/// Takes away stores to variables of the frame that nothing reads.
/// </summary>
/// <remarks>
/// <para>
/// Compilers give a place in the frame to several things one after the other. After a variable has done its work, the same place can get a
/// copy of a structure for the next call. The copy is no variable, but nothing in the machine code says so, except that nobody ever asks
/// for its address or for what was in it.
/// </para>
/// <para>
/// A value that the same block has stored is known, so a load never leads back to the store there. What is left are calls that get the
/// address, and the blocks that come later.
/// </para>
/// <para>
/// Nobody can see such a store, so leaving it out changes nothing. It is only done for variables that no local stands for. In the source,
/// a store to a local of its own can be there although nothing needs it.
/// </para>
/// <para>
/// A method can return the address that it got. Whoever uses an address of unknown origin could read any variable.
/// </para>
/// </remarks>
internal static class DeadFrameStores
{
	/// <summary>
	/// Removes the stores.
	/// </summary>
	/// <param name="method">The method.</param>
	/// <param name="variables">The variables to look at.</param>
	/// <returns>The method itself if there are none.</returns>
	public static LiftedMethod Remove(LiftedMethod method, IReadOnlySet<int> variables)
	{
		if (variables.Count == 0)
		{
			return method;
		}
		HashSet<int>[] read = [.. method.Blocks.Select(b => FindUses(b, variables))];
		LiftedBlock[] blocks = [.. method.Blocks];
		bool isChanged = false;
		for (int i = 0; i < blocks.Length; i++)
		{
			HashSet<int> used = [.. GetReachable(method, i).SelectMany(b => read[b])];
			ImmutableArray<Effect> effects = Remove(blocks[i], variables, used);
			if (effects.Length < blocks[i].Effects.Length)
			{
				isChanged = true;
				blocks[i] = new LiftedBlock(i, blocks[i].Address, blocks[i].Parameters, blocks[i].KnownNonNull, blocks[i].InitializedClasses, effects, blocks[i].Exit, blocks[i].KnownConditions)
				{
					Exception = blocks[i].Exception,
					Handler = blocks[i].Handler,
				};
			}
		}
		return isChanged ? new LiftedMethod(method.Method, method.Terms, method.Variables, [.. blocks], method.Types) : method;
	}

	/// <summary>
	/// Whether a method needs what is in a variable when a block starts, or hands out its address from there on.
	/// </summary>
	public static bool IsUsedFrom(LiftedMethod method, int block, int variable)
	{
		return GetReachable(method, block).Append(block).Any(b => FindUses(method.Blocks[b], new HashSet<int> { variable }).Contains(variable));
	}

	/// <summary>
	/// Goes through a block from its end to its start.
	/// </summary>
	/// <param name="block">The block.</param>
	/// <param name="variables">The variables to look at.</param>
	/// <param name="used">The variables that later blocks use.</param>
	private static ImmutableArray<Effect> Remove(LiftedBlock block, IReadOnlySet<int> variables, HashSet<int> used)
	{
		HashSet<Term> visited = [];
		AddExit(block, used, visited);
		Stack<Effect> kept = [];
		foreach (Effect effect in block.Effects.Reverse())
		{
			if (effect.Kind is EffectKind.Store && FindVariable(effect.Arguments[0]) is { } variable && variables.Contains(variable) && !used.Contains(variable))
			{
				continue;
			}
			if (block.Handler is null)
			{
				// Otherwise the method could throw before it does that, and the handler finds the old value.
				used.ExceptWith(GetAssigned(effect));
			}
			Add(effect, variables, used, visited);
			kept.Push(effect);
		}
		return [.. kept];
	}

	/// <summary>
	/// The variables whose content a block needs from outside, or whose address it uses.
	/// </summary>
	private static HashSet<int> FindUses(LiftedBlock block, IReadOnlySet<int> variables)
	{
		HashSet<int> used = [];
		HashSet<Term> visited = [];
		foreach (Effect effect in block.Effects)
		{
			Add(effect, variables, used, visited);
		}
		AddExit(block, used, visited);
		HashSet<Term> loads = [];
		foreach (Term value in block.Effects.SelectMany(e => e.Arguments).Concat(GetValues(block)))
		{
			AddLoads(value, variables, used, loads);
		}
		return used;
	}

	private static IEnumerable<Term> GetValues(LiftedBlock block)
	{
		IEnumerable<Term> values = GetEdges(block).SelectMany(e => e.Arguments);
		return block.Exit.Value is null ? values : values.Prepend(block.Exit.Value);
	}

	/// <summary>
	/// The ways out of a block, counting that to its handler.
	/// </summary>
	private static IEnumerable<BlockEdge> GetEdges(LiftedBlock block)
	{
		return block.Handler is null ? block.Exit.Edges : block.Exit.Edges.Append(block.Handler);
	}

	private static void AddExit(LiftedBlock block, HashSet<int> used, HashSet<Term> visited)
	{
		foreach (Term value in GetValues(block))
		{
			AddAddresses(value, used, visited);
		}
	}

	private static void Add(Effect effect, IReadOnlySet<int> variables, HashSet<int> used, HashSet<Term> visited)
	{
		if (effect is { Kind: EffectKind.Call or EffectKind.VirtualCall, Method: { } method } && VariableUse.Find(method, effect.Arguments).IsUnknown)
		{
			used.UnionWith(variables);
		}
		bool isStore = effect.Kind is EffectKind.Store && FindVariable(effect.Arguments[0]) is not null;
		HashSet<int> assigned = GetAssigned(effect);
		foreach (Term argument in isStore ? effect.Arguments.RemoveAt(0) : effect.Arguments)
		{
			if (!IsAssigned(argument, assigned))
			{
				AddAddresses(argument, used, visited);
			}
		}
	}

	/// <summary>
	/// The variables that a called method gives a value before anything can read them. What was in them before makes no difference.
	/// </summary>
	private static HashSet<int> GetAssigned(Effect effect)
	{
		if (effect is not { Kind: EffectKind.Call or EffectKind.VirtualCall, Method: { } method })
		{
			return [];
		}
		HashSet<int> assigned = [];
		for (int i = 0; i < effect.Arguments.Length; i++)
		{
			if (effect.Arguments[i].Kind is TermKind.VariableAddress && ParameterRules.IsAssignedFirst(method, i))
			{
				assigned.Add((int)effect.Arguments[i].Value);
			}
		}
		// If the method also gets the variable in another way, it could read it there.
		for (int i = 0; i < effect.Arguments.Length; i++)
		{
			if (FindVariable(effect.Arguments[i]) is { } variable && !(effect.Arguments[i].Kind is TermKind.VariableAddress && ParameterRules.IsAssignedFirst(method, i)))
			{
				assigned.Remove(variable);
			}
		}
		return assigned;
	}

	private static bool IsAssigned(Term argument, HashSet<int> assigned)
	{
		return argument.Kind is TermKind.VariableAddress && assigned.Contains((int)argument.Value);
	}

	/// <summary>
	/// Adds the variables whose address a value contains. A load from a variable does not count: if the block had stored something there
	/// before, it would be that value.
	/// </summary>
	private static void AddAddresses(Term value, HashSet<int> used, HashSet<Term> visited)
	{
		if (!visited.Add(value))
		{
			return;
		}
		if (value.Kind is TermKind.VariableAddress)
		{
			used.Add((int)value.Value);
		}
		bool isLoad = value.Kind is TermKind.Load && FindVariable(value.Arguments[1]) is not null;
		foreach (Term argument in isLoad ? value.Arguments.RemoveAt(1) : value.Arguments)
		{
			AddAddresses(argument, used, visited);
		}
	}

	/// <summary>
	/// Adds the variables from which a value is loaded.
	/// </summary>
	private static void AddLoads(Term value, IReadOnlySet<int> variables, HashSet<int> used, HashSet<Term> visited)
	{
		if (!visited.Add(value))
		{
			return;
		}
		if (value.Kind is TermKind.Load)
		{
			if (FindVariable(value.Arguments[1]) is { } variable)
			{
				used.Add(variable);
			}
			else if (MemoryRules.Split(value.Arguments[1]).Root.Kind is not (TermKind.Argument or TermKind.FieldAddress or TermKind.ElementAddress or TermKind.BoxedValueAddress))
			{
				used.UnionWith(variables);
			}
		}
		foreach (Term argument in value.Arguments)
		{
			AddLoads(argument, variables, used, visited);
		}
	}

	/// <summary>
	/// The blocks that can come after a block, which includes the block itself if it is in a loop.
	/// </summary>
	private static HashSet<int> GetReachable(LiftedMethod method, int start)
	{
		HashSet<int> reachable = [];
		Stack<int> open = new([start]);
		while (open.TryPop(out int block))
		{
			foreach (BlockEdge edge in GetEdges(method.Blocks[block]))
			{
				if (reachable.Add(edge.Target))
				{
					open.Push(edge.Target);
				}
			}
		}
		return reachable;
	}

	private static int? FindVariable(Term address)
	{
		return VariableUse.FindVariable(address);
	}
}
