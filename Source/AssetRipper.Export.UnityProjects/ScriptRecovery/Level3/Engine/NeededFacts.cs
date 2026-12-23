using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

/// <summary>
/// Finds out why a block can do something that the source could not do without a reason: use an object without a check for null, read
/// an array without a look at its length, or check something that is always right.
/// </summary>
/// <remarks>
/// <para>
/// The lifter goes forwards and keeps what all ways into a block have checked, in the names that the first of them has for it. A compiler
/// knows more: a field still has the object that was written into it two blocks ago, the result of a type test is not null behind the
/// branch that has asked for it, and behind <c>if (x == 1)</c> the lowest byte of <c>x</c> is as good as <c>true</c>. This goes backwards
/// from the place that needs a fact and asks for this fact only, so it is only done for methods that have no body without it.
/// </para>
/// <para>
/// Nothing here has to be trusted. The checker proves every fact that a block states for each way into it.
/// </para>
/// </remarks>
internal sealed class NeededFacts
{
	/// <summary>
	/// The number of facts that are followed backwards for one use.
	/// </summary>
	private const int MaximumFacts = 64;

	/// <summary>
	/// The number of constants with which a value is compared.
	/// </summary>
	private const int MaximumNumbers = 32;

	/// <summary>
	/// The number of types of which an object could be.
	/// </summary>
	private const int MaximumTypes = 8;

	private readonly LiftedMethod method;
	private readonly TermFactory terms;
	private readonly EffectRecorder?[] ends;
	private readonly HashSet<(int Block, Term Fact)> facts = [];
	private ImmutableArray<ManagedType>? tested;

	private NeededFacts(LiftedMethod method)
	{
		this.method = method;
		terms = method.Terms;
		ends = new EffectRecorder?[method.Blocks.Length];
	}

	/// <summary>
	/// Adds all facts that blocks need and that hold.
	/// </summary>
	/// <returns>The method with the new facts, or null if there are none.</returns>
	public static LiftedMethod? TryAdd(LiftedMethod method)
	{
		if (method.Blocks.Length == 1)
		{
			return null;
		}
		NeededFacts needed = new(method);
		foreach (LiftedBlock block in method.Blocks.Skip(1))
		{
			needed.AddLengths(block);
			foreach (Term fact in needed.FindUnproven(block))
			{
				needed.TryProve(block.Index, fact);
			}
			needed.AddNumbers(block);
			needed.AddTypes(block);
		}
		return needed.facts.Count == 0 ? null : needed.CreateMethod();
	}

	/// <summary>
	/// Adds the facts that a block has the object for the variables of a lambda expression in a register and that it is the one in the field
	/// of the iterator.
	/// </summary>
	/// <remarks>
	/// The source has the variables, and they are only found if every use goes through the field.
	/// </remarks>
	/// <param name="method">The method, which need not belong to an iterator.</param>
	/// <returns>The method itself if there are none.</returns>
	public static LiftedMethod AddHoistedObjects(LiftedMethod method)
	{
		if (method.Method.Definition is not { Name.Value: "MoveNext", DeclaringType: { } type } || !SourceNames.IsStateMachine(type))
		{
			return method;
		}
		NeededFacts needed = new(method);
		foreach (LiftedBlock block in method.Blocks.Skip(1).Where(b => b.Exception is null))
		{
			for (int i = 0; i < block.Parameters.Length; i++)
			{
				if (block.Parameters[i].Type is not { Definition: { } own } || !SourceNames.IsClosure(own))
				{
					continue;
				}
				Term? known = method.Blocks.SelectMany(b => b.Exit.Edges).Where(e => e.Target == block.Index).Select(e => e.Arguments[i]).FirstOrDefault(a => a.Kind is TermKind.Load);
				if (known is { Arguments: [_, { Kind: TermKind.FieldAddress, Arguments: [{ Kind: TermKind.Argument }] } address] })
				{
					needed.TryProve(block.Index, needed.terms.Equal(block.Parameters[i], needed.terms.Load(needed.terms.Memory(block.Index, 0), address, known.Type!)));
				}
			}
		}
		return needed.facts.Count == 0 ? method : needed.CreateMethod();
	}

	/// <summary>
	/// What has to be true so that a block needs no other checks than the source has: the objects that it uses without a check, as far as
	/// they exist when it starts, the indices that it does not check, and the opposite of what it checks. The last one says that the check
	/// is not needed.
	/// </summary>
	private List<Term> FindUnproven(LiftedBlock block)
	{
		List<Term> result = [];
		HashSet<Term> visited = [];
		EffectRecorder recorder = Start(block);
		foreach (Effect effect in block.Effects)
		{
			AddAll(effect.Arguments);
			switch (effect.Kind)
			{
				case EffectKind.Store:
					AddLocation(effect.Arguments[0]);
					break;
				case EffectKind.Call or EffectKind.VirtualCall when effect.Method is { HasThis: true, Owner.Kind: ManagedTypeKind.Reference }:
					AddObject(effect.Arguments[0]);
					break;
				case EffectKind.ThrowIf:
					Add(terms.Not(effect.Arguments[0]));
					break;
			}
			EffectRepetition.Repeat(recorder, effect, effect.Arguments);
		}
		AddAll(block.Exit.Edges.SelectMany(e => e.Arguments));
		if (block.Exit.Value is { } value)
		{
			AddAll([value]);
		}
		ends[block.Index] = recorder;
		return result;

		void AddAll(IEnumerable<Term> values)
		{
			List<Term> leaves = [];
			foreach (Term value in values)
			{
				TermLeaves.Collect(value, null, visited, leaves);
			}
			foreach (Term leaf in leaves)
			{
				if (leaf.Kind is TermKind.Load)
				{
					AddLocation(leaf.Arguments[1]);
				}
				else if (leaf.Kind is TermKind.ArrayLength)
				{
					AddObject(leaf.Arguments[0]);
				}
			}
		}

		void AddLocation(Term address)
		{
			AddObject(TermLeaves.GetHolder(address));
			while (address.Kind is TermKind.FieldAddress && !address.Arguments.IsEmpty)
			{
				address = address.Arguments[0];
			}
			if (address.Kind is TermKind.ElementAddress && terms.Not(terms.IsOutOfRange(address.Arguments[0], address.Arguments[1])) is var isInside && !recorder.IsRefuted(terms.Not(isInside)))
			{
				Add(isInside);
			}
		}

		void AddObject(Term? reference)
		{
			if (reference is not null && !recorder.KnownNonNull.Contains(reference))
			{
				Add(reference);
			}
		}

		void Add(Term fact)
		{
			if (!fact.IsConstant && IsFromStart(block.Index, fact, []) && !result.Contains(fact))
			{
				result.Add(fact);
			}
		}
	}

	/// <summary>
	/// Finds the parameters of a block that always have the length of an array.
	/// </summary>
	/// <remarks>
	/// The first way into the block says which array that could be. In a loop, the length comes back unchanged.
	/// </remarks>
	private void AddLengths(LiftedBlock block)
	{
		if (block.Parameters.IsEmpty || method.Blocks.Take(block.Index).FirstOrDefault(b => b.Exit.Edges.Any(e => e.Target == block.Index)) is not { } source)
		{
			return;
		}
		BlockEdge edge = source.Exit.Edges.First(e => e.Target == block.Index);
		PathConditions known = new(terms);
		foreach ((int _, Term fact) in facts.Where(f => f.Block == source.Index && ConditionFacts.FindKnownLength(f.Fact) is not null))
		{
			known.Add(fact, true);
		}
		Dictionary<Term, Term> names = [];
		names.TryAdd(GetEnd(source).Memory, terms.Memory(block.Index, 0));
		for (int i = 0; i < edge.Arguments.Length; i++)
		{
			if (edge.Arguments[i].IsReference)
			{
				names.TryAdd(edge.Arguments[i], block.Parameters[i]);
			}
		}
		for (int i = 0; i < edge.Arguments.Length; i++)
		{
			if (block.Parameters[i].Width == 32 && known.Apply(edge.Arguments[i]) is { Kind: TermKind.ZeroExtend, Arguments: [{ Kind: TermKind.ArrayLength }] } length)
			{
				Term fact = terms.Equal(block.Parameters[i], terms.Substitute(length, names));
				if (ConditionFacts.FindKnownLength(fact) is not null && IsFromStart(block.Index, fact, []))
				{
					TryProve(block.Index, fact);
				}
			}
		}
	}

	/// <summary>
	/// Finds the values of numbers that are used in place of a <see cref="bool"/>. The compiler has seen that the number is 0 or 1 there.
	/// </summary>
	private void AddNumbers(LiftedBlock block)
	{
		HashSet<Term> numbers = [];
		foreach ((Term value, ManagedType type) in GetTypedValues(block))
		{
			if (type.IsBoolean && value is not ({ IsConstant: true } or { Kind: TermKind.ZeroExtend }) && value.Type is null)
			{
				FindNumbers(value, numbers, []);
			}
		}
		foreach (Term number in numbers)
		{
			foreach (UInt128 value in FindComparedNumbers(number.Width).Take(MaximumNumbers))
			{
				Term fact = terms.Equal(number, terms.Constant(value, number.Width));
				if (fact.Kind is TermKind.Equal && TryProve(block.Index, fact))
				{
					break;
				}
			}
		}
	}

	/// <summary>
	/// Finds objects that have a more special type than their variables, because a branch has tested it: behind <c>if (x is T)</c>, the
	/// source can use <c>(T)x</c>.
	/// </summary>
	private void AddTypes(LiftedBlock block)
	{
		tested ??= [.. method.Blocks.Select(b => b.Exit.Value).OfType<Term>().Select(v => v.Kind is TermKind.Not ? v.Arguments[0] : v).Where(v => v.Kind is TermKind.IsInstance).Select(v => (ManagedType)v.Tag!).Distinct().Take(MaximumTypes)];
		if (tested.Value.IsEmpty)
		{
			return;
		}
		foreach (Term value in GetTypedValues(block).Where(v => v.Type.Kind is ManagedTypeKind.Reference && v.Value.IsReference && v.Value.Type is { } own && own != v.Type).Select(v => v.Value).Distinct())
		{
			foreach (ManagedType type in tested.Value)
			{
				if (IsFromStart(block.Index, value, []) && terms.IsInstance(value, type) is { IsConstant: false } fact)
				{
					TryProve(block.Index, fact);
				}
			}
		}
	}

	/// <summary>
	/// The values that a block passes to something with a type.
	/// </summary>
	private IEnumerable<(Term Value, ManagedType Type)> GetTypedValues(LiftedBlock block)
	{
		foreach (Effect effect in block.Effects)
		{
			if (effect.Kind is EffectKind.Store)
			{
				yield return (effect.Arguments[1], effect.Type!);
			}
			else if (effect.Kind is EffectKind.Call or EffectKind.VirtualCall)
			{
				for (int i = 0; i < effect.Arguments.Length; i++)
				{
					yield return (effect.Arguments[i], effect.Method!.ArgumentTypes[i]);
				}
			}
		}
		if (block.Exit is { Kind: BlockExitKind.Return, Value: { } result })
		{
			yield return (result, method.Method.ReturnType);
		}
		foreach (BlockEdge edge in block.Exit.Edges)
		{
			for (int i = 0; i < edge.Arguments.Length; i++)
			{
				if (method.Blocks[edge.Target].Parameters[i].Type is { } type)
				{
					yield return (edge.Arguments[i], type);
				}
			}
		}
	}

	/// <summary>
	/// The arguments and parameters in a value.
	/// </summary>
	private static void FindNumbers(Term value, HashSet<Term> numbers, HashSet<Term> visited)
	{
		if (!visited.Add(value))
		{
			return;
		}
		if (value.Kind is TermKind.Argument or TermKind.Symbol && !value.IsReference && value.Width is 8 or 16 or 32 or 64)
		{
			numbers.Add(value);
			return;
		}
		foreach (Term operand in TermLeaves.GetOperands(value))
		{
			FindNumbers(operand, numbers, visited);
		}
	}

	/// <summary>
	/// The constants with which the method compares something, and the numbers of the cases of a switch.
	/// </summary>
	private IEnumerable<UInt128> FindComparedNumbers(int width)
	{
		return method.Blocks.SelectMany(b => b.Exit switch
		{
			{ Kind: BlockExitKind.Switch, Value: { } number } exit when number.Width == width => Enumerable.Range(0, exit.Edges.Length - 1).Select(i => (UInt128)i),
			{ Kind: BlockExitKind.Branch, Value: { } condition } when (condition.Kind is TermKind.Not ? condition.Arguments[0] : condition) is { Kind: TermKind.Equal, Arguments: [{ } number, { IsConstant: true } constant] } && number.Width == width => [constant.Value],
			_ => Enumerable.Empty<UInt128>(),
		}).Distinct();
	}

	/// <summary>
	/// Whether a value exists when a block starts: it is made of arguments, parameters of the block and what is in memory then.
	/// </summary>
	private bool IsFromStart(int block, Term term, HashSet<Term> visited)
	{
		return !visited.Add(term) || (term.Kind switch
		{
			TermKind.Result or TermKind.MemoryUpdate => false,
			TermKind.Memory => term == terms.Memory(block, 0),
			_ => term.Arguments.All(a => IsFromStart(block, a, visited)),
		});
	}

	/// <summary>
	/// Shows that something holds on each way into a block. What is needed for that before the block becomes a fact, too.
	/// </summary>
	/// <remarks>
	/// In a loop, a fact is needed for itself. It holds in the first round because of the way into the loop, and in every other one because
	/// it did in the round before.
	/// </remarks>
	/// <param name="block">The number of the block.</param>
	/// <param name="fact">A condition, or a reference that is not null.</param>
	private bool TryProve(int block, Term fact)
	{
		HashSet<(int Block, Term Fact)> open = [(block, fact)];
		Queue<(int Block, Term Fact)> pending = new(open);
		while (pending.TryDequeue(out (int Block, Term Fact) current))
		{
			if (method.Blocks[current.Block].Exception is not null)
			{
				// Every effect of a try block leads to its handler, and not only the end of a block.
				return false;
			}
			foreach (LiftedBlock source in method.Blocks)
			{
				for (int i = 0; i < source.Exit.Edges.Length; i++)
				{
					if (source.Exit.Edges[i].Target != current.Block)
					{
						continue;
					}
					if (FindReason(source, i, current.Fact) is not { } reason)
					{
						return false;
					}
					if (reason != terms.True && !facts.Contains((source.Index, reason)) && open.Add((source.Index, reason)))
					{
						if (open.Count > MaximumFacts)
						{
							return false;
						}
						pending.Enqueue((source.Index, reason));
					}
				}
			}
		}
		facts.UnionWith(open);
		return true;
	}

	/// <summary>
	/// What has to hold when a block starts, so that a fact holds in the next one.
	/// </summary>
	/// <param name="source">The block.</param>
	/// <param name="index">The number of the way to the next one.</param>
	/// <param name="fact">The fact, in terms of the next block.</param>
	/// <returns>The fact in terms of the block, true if nothing has to be known for that, or null if it does not have to hold.</returns>
	private Term? FindReason(LiftedBlock source, int index, Term fact)
	{
		BlockEdge edge = source.Exit.Edges[index];
		EffectRecorder end = GetEnd(source);
		Dictionary<Term, Term> values = [];
		values.Add(terms.Memory(edge.Target, 0), end.Memory);
		foreach ((Term parameter, Term argument) in method.Blocks[edge.Target].Parameters.Zip(edge.Arguments))
		{
			values.Add(parameter, argument);
		}
		Term value = terms.Substitute(fact, values);
		PathConditions conditions = new(terms);
		foreach (Term condition in source.KnownConditions)
		{
			conditions.Add(conditions.Apply(condition), true);
		}
		if (source.Exit is { Kind: BlockExitKind.Branch, Value: { } decision })
		{
			conditions.Add(conditions.Apply(decision), index == 0);
		}
		else if (source.Exit is { Kind: BlockExitKind.Switch, Value: { } number } && index < source.Exit.Edges.Length - 1)
		{
			conditions.Add(conditions.Apply(terms.Equal(number, terms.Constant((UInt128)index, number.Width))), true);
		}
		bool holds = fact.Width == 1
			? value == terms.True || end.IsRefuted(terms.Not(value)) || conditions.Apply(value) == terms.True
			: end.KnownNonNull.Contains(value) || conditions.IsNotNull(value);
		return holds ? terms.True
			: source.Index > 0 && !value.IsConstant && (fact.Width == 1 || value.IsReference) && IsFromStart(source.Index, value, []) ? value
			: null;
	}

	/// <summary>
	/// What is known at the end of a block.
	/// </summary>
	private EffectRecorder GetEnd(LiftedBlock block)
	{
		if (ends[block.Index] is not { } end)
		{
			end = Start(block);
			foreach (Effect effect in block.Effects)
			{
				EffectRepetition.Repeat(end, effect, effect.Arguments);
			}
			ends[block.Index] = end;
		}
		return end;
	}

	private EffectRecorder Start(LiftedBlock block)
	{
		return EffectRecorder.Start(terms, block);
	}

	private LiftedMethod CreateMethod()
	{
		ILookup<int, Term> added = facts.ToLookup(f => f.Block, f => f.Fact);
		return new LiftedMethod(method.Method, terms, method.Variables, [.. method.Blocks.Select(Extend)], method.Types);

		LiftedBlock Extend(LiftedBlock block)
		{
			return added.Contains(block.Index)
				? new LiftedBlock(block.Index, block.Address, block.Parameters, Join(block.KnownNonNull, false), block.InitializedClasses, block.Effects, block.Exit, Join(block.KnownConditions, true)) { Exception = block.Exception, Handler = block.Handler }
				: block;

			ImmutableArray<Term> Join(ImmutableArray<Term> known, bool areConditions)
			{
				return [.. known.Union(added[block.Index].Where(f => f.Width == 1 == areConditions)).OrderBy(t => t.Id)];
			}
		}
	}
}
