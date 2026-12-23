using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;

/// <summary>
/// What the machine code of a method does, in a form in which it can take the place of a call.
/// </summary>
/// <remarks>
/// Produced by <see cref="ICalleeSummaries"/>. Nothing in it ever changes, so methods that are recovered at the same time can share it.
/// </remarks>
internal sealed class CalleeMeaning
{
	private readonly HashSet<object> members = [];
	private ILookup<Term, Term>? loads;
	private ulong[]? exitArguments;

	/// <summary>
	/// The method and its blocks. The terms belong to a factory of their own.
	/// </summary>
	public LiftedMethod Method { get; }

	/// <summary>
	/// The IL arguments in the terms of the method.
	/// </summary>
	public ImmutableArray<Term> Arguments { get; }

	/// <summary>
	/// The addresses of the frame variables in the terms of the method.
	/// </summary>
	public ImmutableArray<Term> Variables { get; }

	/// <summary>
	/// For each block, the memory at its start and after each of its effects. An entry is null if the memory is still the one before,
	/// apart from what the effect has stored.
	/// </summary>
	public ImmutableArray<ImmutableArray<Term?>> Memories { get; }

	/// <summary>
	/// The fields that the method uses, the methods that it calls, and the classes that it initializes.
	/// </summary>
	public IReadOnlySet<object> Members => members;

	public CalleeMeaning(LiftedMethod method)
	{
		Method = method;
		Arguments = [.. method.Method.ArgumentTypes.Select((t, i) => method.Terms.Argument(i, t))];
		Variables = [.. method.Variables.Select(v => method.Terms.VariableAddress(v.Index, v.Type))];
		Memories = [.. method.Blocks.Select(FindMemories)];
		foreach (Effect effect in method.Blocks.SelectMany(b => b.Effects))
		{
			if (effect.Method is not null)
			{
				members.Add(effect.Method);
			}
			else if (effect.Kind is EffectKind.ClassInitialization)
			{
				members.Add(effect.Type!);
			}
		}
		foreach (Term term in FindTerms())
		{
			if (term is { Kind: TermKind.FieldAddress, Tag: { } field })
			{
				members.Add(field);
			}
			if (term.Kind is TermKind.Member && method.Types?.GetLeaves(term.Arguments[0].Type!) is { } leaves)
			{
				members.UnionWith(leaves[(int)term.Value].Path);
			}
		}
	}

	/// <summary>
	/// The arguments on which the way out of a block depends, one bit for each. The last bit stands for all from there on.
	/// </summary>
	/// <param name="index">The number of the block.</param>
	public ulong GetExitArguments(int index)
	{
		// Several threads can only find the same.
		if (Volatile.Read(ref exitArguments) is not { } found)
		{
			found = [.. Method.Blocks.Select(b => b.Exit.Value is { } value ? FindArguments(value) : 0)];
			Volatile.Write(ref exitArguments, found);
		}
		return found[index];
	}

	/// <summary>
	/// Whether the way out of any block depends on an argument.
	/// </summary>
	public bool IsInCondition(int argument)
	{
		for (int i = 0; i < Method.Blocks.Length; i++)
		{
			if (Method.Blocks[i].Exit.Kind is BlockExitKind.Branch && (GetExitArguments(i) & GetArgumentBit(argument)) != 0)
			{
				return true;
			}
		}
		return false;
	}

	/// <summary>
	/// The bit of <see cref="GetExitArguments"/> for an argument.
	/// </summary>
	public static ulong GetArgumentBit(int index)
	{
		return 1UL << int.Min(index, 63);
	}

	private static ulong FindArguments(Term value)
	{
		ulong found = 0;
		TermSearch.Exists(value, t =>
		{
			found |= t.Kind is TermKind.Argument ? GetArgumentBit((int)t.Value) : 0;
			return false;
		});
		return found;
	}

	/// <summary>
	/// Forgets what was only needed to lift the method. There are many thousand meanings, and they stay until the end.
	/// </summary>
	public void Trim()
	{
		Method.Terms.Close();
		members.TrimExcess();
	}

	/// <summary>
	/// The values that the method reads from a memory.
	/// </summary>
	public IEnumerable<Term> GetLoads(Term memory)
	{
		// Hardly any method is asked. Several threads can only find the same.
		return (loads ??= FindTerms().Where(t => t.Kind is TermKind.Load).ToLookup(t => t.Arguments[0]))[memory];
	}

	private ImmutableArray<Term?> FindMemories(LiftedBlock block)
	{
		EffectRecorder recorder = EffectRecorder.Start(Method.Terms, block);
		ImmutableArray<Term?>.Builder memories = ImmutableArray.CreateBuilder<Term?>(block.Effects.Length + 1);
		memories.Add(recorder.Memory);
		Term last = recorder.Memory;
		foreach (Effect effect in block.Effects)
		{
			EffectRepetition.Repeat(recorder, effect, effect.Arguments);
			bool isNew = recorder.Memory != last && recorder.Memory.Kind is TermKind.Memory;
			memories.Add(isNew ? recorder.Memory : null);
			last = recorder.Memory;
		}
		return memories.MoveToImmutable();
	}

	/// <summary>
	/// Everything that the values of the method consist of.
	/// </summary>
	private HashSet<Term> FindTerms()
	{
		HashSet<Term> visited = [];
		foreach (LiftedBlock block in Method.Blocks)
		{
			foreach (Term argument in block.Effects.SelectMany(e => e.Arguments).Concat(block.Exit.Edges.SelectMany(e => e.Arguments)))
			{
				Visit(argument);
			}
			if (block.Exit.Value is not null)
			{
				Visit(block.Exit.Value);
			}
		}
		return visited;

		void Visit(Term term)
		{
			if (visited.Add(term))
			{
				foreach (Term argument in term.Arguments)
				{
					Visit(argument);
				}
			}
		}
	}
}
