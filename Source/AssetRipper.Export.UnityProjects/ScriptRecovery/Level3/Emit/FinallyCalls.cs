using AsmResolver.DotNet;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Globalization;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// Puts the calls of the <c>finally</c> blocks of an iterator back.
/// </summary>
/// <remarks>
/// <para>
/// C# compilers make a method of each <c>finally</c> block, because <c>MoveNext</c> and <c>Dispose</c> need it. It first says in the state
/// that the iterator has left the <c>try</c> block. These methods are small, so native compilers mostly put them into both. The decompiler
/// only finds the block by its method.
/// </para>
/// <para>
/// The name of the method has the number of the block, and so has the state inside of it: -3 is the first one, -4 the second. So the state
/// before says which method it can be. This is only a plan, like every other call that is put back.
/// </para>
/// </remarks>
internal sealed class FinallyCalls
{
	private const int MaximumCalls = 32;
	private const int FirstState = -3;
	private const string StateField = "<>1__state";
	private const string MethodPrefix = "<>m__Finally";
	private const string DisposeMethod = "System.IDisposable.Dispose";

	private readonly ICalleeSummaries summaries;
	private readonly EmissionRules rules;
	private readonly InlinedCallSearch search;
	private readonly Dictionary<int, CalleeMeaning> methods = [];

	private FinallyCalls(ICalleeSummaries summaries, EmissionRules rules, InlinedCallSearch search)
	{
		this.summaries = summaries;
		this.rules = rules;
		this.search = search;
	}

	/// <summary>
	/// Replaces the code of such methods.
	/// </summary>
	/// <param name="model">The types of the game.</param>
	/// <param name="summaries">What methods do.</param>
	/// <param name="rules">What the source of the method can name.</param>
	/// <param name="search">What was already found in the method.</param>
	/// <param name="method">The method, which need not belong to an iterator.</param>
	/// <returns>The method itself if there is nothing to replace.</returns>
	public static LiftedMethod Restore(ManagedModel model, ICalleeSummaries summaries, EmissionRules rules, InlinedCallSearch search, LiftedMethod method)
	{
		if (method.Method.Definition is not { Name.Value: "MoveNext" or DisposeMethod, DeclaringType: { } type } || !SourceNames.IsStateMachine(type))
		{
			return method;
		}
		FinallyCalls finder = new(summaries, rules, search);
		foreach (MethodDefinition definition in type.Methods.Where(m => m.Name!.Value.StartsWith(MethodPrefix, StringComparison.Ordinal)))
		{
			if (int.TryParse(definition.Name!.Value.AsSpan(MethodPrefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out int number)
				&& summaries.FindMeaning(model.GetManagedMethod(method.Method.Owner, definition, [])) is { } meaning)
			{
				finder.methods.TryAdd(FirstState + 1 - number, meaning);
			}
		}
		if (finder.methods.Count > 0 && method.Method.Definition.Name != "MoveNext")
		{
			LiftedMethod joined = JoinStores(method);
			if (joined != method && finder.ReplaceAny(joined) is { } first)
			{
				method = first;
			}
		}
		for (int i = 0; i < MaximumCalls && finder.methods.Count > 0; i++)
		{
			LiftedMethod? changed = method.Method.Definition.Name == "MoveNext" ? finder.ReplaceNext(method) : finder.ReplaceAny(method);
			if (changed is null)
			{
				break;
			}
			method = changed;
		}
		return method;
	}

	/// <summary>
	/// Replaces the code of <c>Dispose</c> in the handlers of <c>MoveNext</c>. The iterator disposes itself if anything goes wrong, and Clang
	/// puts the code for that into the handler.
	/// </summary>
	/// <inheritdoc cref="Restore"/>
	public static LiftedMethod RestoreDispose(ManagedModel model, ICalleeSummaries summaries, EmissionRules rules, InlinedCallSearch search, LiftedMethod method)
	{
		if (method.Method.Definition is not { Name.Value: "MoveNext", DeclaringType: { } type } || !SourceNames.IsStateMachine(type)
			|| type.Methods.FirstOrDefault(m => m.Name == DisposeMethod) is not { } definition
			|| summaries.FindMeaning(model.GetManagedMethod(method.Method.Owner, definition, [])) is not { } dispose)
		{
			return method;
		}
		FinallyCalls finder = new(summaries, rules, search);
		foreach (int index in method.Blocks.Where(b => b is { Exception: not null, Handler: null }).Select(b => b.Index))
		{
			if (finder.Replace(method, index, 0, dispose) is not { } changed)
			{
				continue;
			}
			LiftedBlock block = changed.Blocks[index];
			if (block.Exit is { Kind: BlockExitKind.Jump, Edges: [BlockEdge edge] } && changed.Blocks[edge.Target] is { Effects.IsEmpty: true, Exit: { Kind: BlockExitKind.Rethrow, Value: { } passed } } last && last.Parameters.IndexOf(passed) is >= 0 and int parameter)
			{
				changed = new LiftedMethod(changed.Method, changed.Terms, changed.Variables, changed.Blocks.SetItem(index, block.Change(BlockExit.Rethrow(edge.Arguments[parameter]))), changed.Types);
			}
			method = changed;
		}
		return method;
	}

	/// <summary>
	/// Puts the store of the state into the block behind it, if exceptions of that one go to a handler. The store cannot throw anything, so
	/// that makes no difference, and it belongs to the same method as what follows.
	/// </summary>
	private static LiftedMethod JoinStores(LiftedMethod method)
	{
		LiftedBlock[] blocks = [.. method.Blocks];
		int[] arrivals = new int[blocks.Length];
		foreach (BlockEdge edge in blocks.SelectMany(b => b.Handler is null ? b.Exit.Edges : b.Exit.Edges.Add(b.Handler)))
		{
			arrivals[edge.Target]++;
		}
		bool hasChanged = false;
		foreach (LiftedBlock block in method.Blocks)
		{
			if (block is { Handler: null, Effects: [.., Effect last], Exit: { Kind: BlockExitKind.Jump, Edges: [BlockEdge edge] } }
				&& GetNewState(last) is not null && !block.CanThrow && arrivals[edge.Target] == 1
				&& blocks[edge.Target] is { Handler: { Arguments.IsEmpty: true } handler, Exception: null } next)
			{
				BlockReplay replay = new(method.Terms, block.Index, (block.KnownNonNull, block.InitializedClasses, block.KnownConditions), true);
				if (replay.TryAppend(block, block.Parameters, null, block.Exception) && replay.TryAppend(next, edge.Arguments, null))
				{
					blocks[block.Index] = new LiftedBlock(block.Index, block.Address, block.Parameters, block.KnownNonNull, block.InitializedClasses, replay.Effects, replay.Resolve(next.Exit), block.KnownConditions)
					{
						Exception = block.Exception,
						Handler = handler,
					};
					blocks[next.Index] = new LiftedBlock(next.Index, next.Address, [], [], [], [], BlockExit.Return(null));
					hasChanged = true;
				}
			}
		}
		return hasChanged ? new LiftedMethod(method.Method, method.Terms, method.Variables, [.. blocks], method.Types) : method;
	}

	/// <summary>
	/// Replaces the first place where the iterator leaves a <c>try</c> block, following the states from the first one.
	/// </summary>
	private LiftedMethod? ReplaceNext(LiftedMethod method)
	{
		if (method.Blocks[0].Exit is not { Kind: BlockExitKind.Switch or BlockExitKind.Branch } dispatch || !method.Blocks[0].Effects.IsEmpty)
		{
			return null;
		}
		HashSet<int> visited = [0];
		Queue<(int Block, int State)> open = new([(dispatch.Edges[0].Target, -1)]);
		while (open.TryDequeue(out (int Block, int State) place))
		{
			if (!visited.Add(place.Block))
			{
				continue;
			}
			LiftedBlock block = method.Blocks[place.Block];
			int state = place.State;
			for (int i = 0; i < block.Effects.Length; i++)
			{
				if (FindCalled(block.Effects[i]) is { } called)
				{
					state = GetOuterState(called);
				}
				if (GetNewState(block.Effects[i]) is not { } next)
				{
					continue;
				}
				if (next > 0)
				{
					// The iterator goes on in the same try block after its value.
					if (next < dispatch.Edges.Length - 1)
					{
						open.Enqueue((dispatch.Edges[next].Target, state));
					}
					continue;
				}
				if (state <= FirstState && next > state && methods.TryGetValue(state, out CalleeMeaning? candidate) && Replace(method, block.Index, i, candidate) is { } changed)
				{
					return changed;
				}
				state = next;
			}
			foreach (BlockEdge edge in block.Exit.Edges)
			{
				open.Enqueue((edge.Target, state));
			}
		}
		return null;
	}

	/// <summary>
	/// Replaces the first place in <c>Dispose</c> that can only be one of the methods. Its state is the one that it was called in.
	/// </summary>
	private LiftedMethod? ReplaceAny(LiftedMethod method)
	{
		// Two loops over the same type of enumerator have the same code for both blocks, but each of them has its own state.
		foreach ((int state, CalleeMeaning candidate) in methods)
		{
			int block = IteratorDispatch.FindBlock(method, state);
			if (block > 0 && method.Blocks[block].Effects is [Effect first, ..] && GetNewState(first) is not null && Replace(method, block, 0, candidate) is { } changed)
			{
				return changed;
			}
		}
		foreach (LiftedBlock block in method.Blocks)
		{
			for (int i = 0; i < block.Effects.Length; i++)
			{
				if (GetNewState(block.Effects[i]) is not null)
				{
					LiftedMethod[] changed = [.. methods.Values.Select(m => Replace(method, block.Index, i, m)).OfType<LiftedMethod>()];
					if (changed is [LiftedMethod only])
					{
						return only;
					}
				}
			}
		}
		return null;
	}

	private LiftedMethod? Replace(LiftedMethod method, int block, int effect, CalleeMeaning candidate)
	{
		HiddenMember place = new(block, effect, method.Method.Owner, method.Method.Owner);
		return candidate.Method.Blocks.Length == 1
			? InlinedCodeMatcher.Find(method, search, rules, summaries, place, candidate) is { } code && code.End > effect ? CallInsertion.Insert(method, code) : null
			: RegionMatcher.Find(method, search, new BlockReads(method), rules, summaries, place, candidate)?.Method;
	}

	/// <summary>
	/// One of the methods, if an effect calls it.
	/// </summary>
	private CalleeMeaning? FindCalled(Effect effect)
	{
		return effect is { Kind: EffectKind.Call, Method: { } callee } ? methods.Values.FirstOrDefault(m => m.Method.Method == callee) : null;
	}

	/// <summary>
	/// The state behind a <c>finally</c> block, which is the first thing that its method stores.
	/// </summary>
	private static int GetOuterState(CalleeMeaning method)
	{
		return method.Method.Blocks[0].Effects.Select(GetNewState).FirstOrDefault(s => s is not null) ?? -1;
	}

	/// <summary>
	/// The number that an effect stores as the state, or null.
	/// </summary>
	private static int? GetNewState(Effect effect)
	{
		return effect is { Kind: EffectKind.Store, Arguments: [{ Kind: TermKind.FieldAddress, Tag: ManagedField { Definition.Name.Value: StateField }, Arguments: [{ Kind: TermKind.Argument }] }, { IsConstant: true } value] }
			? unchecked((int)(uint)value.Value)
			: null;
	}
}
