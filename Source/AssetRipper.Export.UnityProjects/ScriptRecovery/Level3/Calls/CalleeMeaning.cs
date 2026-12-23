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
	private readonly ILookup<Term, Term> loads;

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
		HashSet<Term> visited = [];
		foreach (LiftedBlock block in method.Blocks)
		{
			foreach (Effect effect in block.Effects)
			{
				if (effect.Method is not null)
				{
					members.Add(effect.Method);
				}
				else if (effect.Kind is EffectKind.ClassInitialization)
				{
					members.Add(effect.Type!);
				}
				foreach (Term argument in effect.Arguments)
				{
					FindMembers(argument, visited);
				}
			}
			foreach (Term value in block.Exit.Edges.SelectMany(e => e.Arguments))
			{
				FindMembers(value, visited);
			}
			if (block.Exit.Value is not null)
			{
				FindMembers(block.Exit.Value, visited);
			}
		}
		loads = visited.Where(t => t.Kind is TermKind.Load).ToLookup(t => t.Arguments[0]);
	}

	/// <summary>
	/// Forgets what was only needed to lift the method. There are many thousand meanings, and they stay until the end.
	/// </summary>
	public void Trim()
	{
		Method.Terms.KeepOnly(
		[
			.. Arguments,
			.. Memories.SelectMany(m => m).OfType<Term>(),
			.. Method.Blocks.SelectMany(b => (IEnumerable<Term>)
			[
				.. b.Parameters,
				.. b.KnownNonNull,
				.. b.KnownConditions,
				.. b.Effects.SelectMany(e => e.Arguments),
				.. b.Exit.Edges.SelectMany(e => e.Arguments),
				.. b.Exit.Value is { } value ? [value] : Array.Empty<Term>(),
			]),
		]);
	}

	/// <summary>
	/// The values that the method reads from a memory.
	/// </summary>
	public IEnumerable<Term> GetLoads(Term memory)
	{
		return loads[memory];
	}

	private ImmutableArray<Term?> FindMemories(LiftedBlock block)
	{
		EffectRecorder recorder = new(Method.Terms, block.Index, block.KnownNonNull, block.InitializedClasses, block.KnownConditions);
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

	private void FindMembers(Term term, HashSet<Term> visited)
	{
		if (!visited.Add(term))
		{
			return;
		}
		if (term is { Kind: TermKind.FieldAddress, Tag: { } field })
		{
			members.Add(field);
		}
		if (term.Kind is TermKind.Member && Method.Types?.GetLeaves(term.Arguments[0].Type!) is { } leaves)
		{
			members.UnionWith(leaves[(int)term.Value].Path);
		}
		foreach (Term argument in term.Arguments)
		{
			FindMembers(argument, visited);
		}
	}
}
