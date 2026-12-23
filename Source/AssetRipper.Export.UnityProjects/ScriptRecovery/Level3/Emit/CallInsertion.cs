using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// Writes a block again with a call in place of the code of the callee.
/// </summary>
/// <remarks>
/// The numbers of results and memories change behind the call, so every value is translated. A value that is read from memory is read at
/// the last moment at which that is still possible.
/// </remarks>
internal sealed class CallInsertion
{
	private readonly TermFactory terms;
	private readonly ITypeLayout? types;
	private readonly ImmutableArray<FrameVariable> variables;
	private readonly LiftedBlock block;
	private readonly InlinedCode code;
	private readonly EffectRecorder original;
	private readonly EffectRecorder changed;
	private readonly List<Term> loads = [];
	private readonly Dictionary<Term, Term> values = [];
	private readonly Dictionary<int, List<(Term Address, ManagedType Type, Term Value)>> outputs = [];
	private Term? result;

	private CallInsertion(LiftedMethod method, InlinedCode code)
	{
		terms = method.Terms;
		types = method.Types;
		variables = method.Variables;
		block = method.Blocks[code.Block];
		this.code = code;
		original = EffectRecorder.Start(terms, block);
		changed = EffectRecorder.Start(terms, block);
		HashSet<Term> visited = [];
		foreach (Term value in block.Effects.SelectMany(e => e.Arguments).Concat(GetExitValues(block.Exit)).Concat(code.Arguments))
		{
			FindLoads(value, visited);
		}
	}

	/// <summary>
	/// Puts a call into a method.
	/// </summary>
	/// <returns>The new method, or null if something would be used before it exists.</returns>
	public static LiftedMethod? Insert(LiftedMethod method, InlinedCode code)
	{
		LiftedBlock block = new CallInsertion(method, code).Run();
		if (!AreResultsKnown(block))
		{
			return null;
		}
		return new LiftedMethod(method.Method, method.Terms, method.Variables, method.Blocks.SetItem(block.Index, block), method.Types);
	}

	/// <summary>
	/// Whether every effect and the exit only use the results of effects before them. A result of the code that the call has replaced does
	/// not exist any more, and the callee need not return it.
	/// </summary>
	private static bool AreResultsKnown(LiftedBlock block)
	{
		HashSet<Term> results = [];
		HashSet<Term> visited = [];
		foreach (Effect effect in block.Effects)
		{
			if (!effect.Arguments.All(IsKnown))
			{
				return false;
			}
			if (effect.Result is not null)
			{
				results.Add(TermLeaves.Unwrap(effect.Result));
			}
		}
		return GetExitValues(block.Exit).All(IsKnown);

		bool IsKnown(Term term)
		{
			return visited.Contains(term) || ((term.Kind is not TermKind.Result || results.Contains(term)) && term.Arguments.All(IsKnown) && visited.Add(term));
		}
	}

	private LiftedBlock Run()
	{
		ReadLoads();
		// A check in a block before can be about the value that the call returns now.
		HashSet<Term> added = [.. block.KnownNonNull];
		for (int i = 0; i <= block.Effects.Length; i++)
		{
			if (i == code.Start)
			{
				AddCall();
			}
			if (i == block.Effects.Length)
			{
				break;
			}
			if (i < code.Start || i >= code.End)
			{
				RepeatEffect(block.Effects[i]);
				continue;
			}
			EffectRepetition.Repeat(original, block.Effects[i], block.Effects[i].Arguments);
			if (i == code.End - 1)
			{
				// The block knows more about memory behind the code than behind a call: an object that was checked before is still the same.
				added.UnionWith(original.KnownNonNull);
				ReadLoads();
				SetResult();
				FindOutputs();
			}
		}
		// What was checked needs no check behind the call. The block says so at its start, where nobody asks.
		IEnumerable<Term> known = added.OrderBy(t => t.Id).Select(Translate).Where(t => !changed.KnownNonNull.Contains(t));
		return new LiftedBlock(block.Index, block.Address, block.Parameters, [.. block.KnownNonNull.Union(known)], block.InitializedClasses, [.. changed.Effects], TranslateExit(), block.KnownConditions) { Exception = block.Exception, Handler = block.Handler };
	}

	/// <summary>
	/// Calls the method with the values that its arguments have here.
	/// </summary>
	private void AddCall()
	{
		bool isValue = code.Start == code.End;
		long origin = code.Start < block.Effects.Length ? block.Effects[code.Start].Origin : 0;
		ImmutableArray<Term> arguments = [.. code.Arguments.Select(Translate)];
		result = changed.Call(origin, code.Callee.Method.Method, arguments, isValue ? CalleeEvidence.InlinedValue : CalleeEvidence.InlinedCode, code.Frames,
			!block.Effects[code.Start..code.End].Any(e => e.CanThrow));
		if (isValue)
		{
			SetResult();
		}
	}

	/// <summary>
	/// Uses the result of the call wherever the block has computed the same value.
	/// </summary>
	private void SetResult()
	{
		if (code.Value is null)
		{
			return;
		}
		foreach (ValueForm form in ValueForm.GetAll(code.Value))
		{
			values[form.Form] = form.Apply(terms, types, result!, code.Callee.Method.Method.ReturnType);
			loads.Remove(form.Form);
		}
		ReadLoads();
	}

	/// <summary>
	/// Finds out what the callee leaves in its variables. If the block hands one of them to the next method, it gets the return value there.
	/// </summary>
	private void FindOutputs()
	{
		foreach (int variable in code.Frames.SelectMany(f => f.Variables))
		{
			ManagedType type = variables[variable].Type;
			Term root = terms.VariableAddress(variable, type);
			if (type.Kind is not ManagedTypeKind.Struct || types?.GetLeaves(type) is not { } leaves)
			{
				continue;
			}
			List<(Term, ManagedType, Term)> content = [];
			foreach (LayoutLeaf leaf in leaves)
			{
				Term address = StructureExpressions.GetAddress(terms, root, leaf.Path);
				Term value = original.Load(address, leaf.Type);
				if (!CanTranslate(value, []))
				{
					break;
				}
				content.Add((address, leaf.Type, Translate(value)));
			}
			if (content.Count == leaves.Length)
			{
				outputs[variable] = content;
			}
		}
	}

	/// <summary>
	/// Stores the return value to a variable of the callee, right before something uses the variable.
	/// </summary>
	private void StoreOutput(Effect effect)
	{
		foreach (Term argument in effect.Arguments)
		{
			if (VariableUse.FindVariable(argument) is { } variable && outputs.Remove(variable, out List<(Term Address, ManagedType Type, Term Value)>? content))
			{
				foreach ((Term address, ManagedType type, Term value) in content)
				{
					changed.Store(effect.Origin, address, type, value);
				}
			}
		}
	}

	private void RepeatEffect(Effect effect)
	{
		StoreOutput(effect);
		Term? here = EffectRepetition.Repeat(changed, effect, [.. effect.Arguments.Select(Translate)]);
		EffectRepetition.Repeat(original, effect, effect.Arguments);
		if (effect.Result is not null)
		{
			values[TermLeaves.Unwrap(effect.Result)] = TermLeaves.Unwrap(here!);
		}
		ReadLoads();
	}

	/// <summary>
	/// Reads everything from memory that the block could read at this point.
	/// </summary>
	private void ReadLoads()
	{
		foreach (Term load in loads)
		{
			ManagedType type = (ManagedType)load.Tag!;
			if (TermLeaves.Unwrap(original.Load(load.Arguments[1], type)) == load && CanTranslate(load.Arguments[1], []))
			{
				values[load] = TermLeaves.Unwrap(changed.Load(Translate(load.Arguments[1]), type));
			}
		}
	}

	/// <summary>
	/// Whether the results that a value depends on exist already.
	/// </summary>
	/// <param name="term">The value.</param>
	/// <param name="visited">What was already looked at.</param>
	private bool CanTranslate(Term term, HashSet<Term> visited)
	{
		if (!visited.Add(term) || values.ContainsKey(term))
		{
			return true;
		}
		if (term.Kind is TermKind.Result or TermKind.Load)
		{
			return false;
		}
		foreach (Term operand in TermLeaves.GetOperands(term))
		{
			if (!CanTranslate(operand, visited))
			{
				return false;
			}
		}
		return true;
	}

	private BlockExit TranslateExit()
	{
		BlockExit exit = block.Exit;
		ImmutableArray<BlockEdge> edges = [.. exit.Edges.Select(e => new BlockEdge(e.Target, [.. e.Arguments.Select(Translate)]))];
		Term? value = exit.Value is null ? null : Translate(exit.Value);
		return exit.Kind switch
		{
			BlockExitKind.Return => BlockExit.Return(value),
			BlockExitKind.Throw => BlockExit.Throw(value!),
			BlockExitKind.Rethrow => BlockExit.Rethrow(value),
			BlockExitKind.Jump => BlockExit.Jump(edges[0]),
			BlockExitKind.Branch => BlockExit.Branch(value!, edges[0], edges[1]),
			_ => BlockExit.Switch(value!, edges[..^1], edges[^1]),
		};
	}

	private Term Translate(Term term)
	{
		return terms.Substitute(term, values);
	}

	private static IEnumerable<Term> GetExitValues(BlockExit exit)
	{
		IEnumerable<Term> values = exit.Edges.SelectMany(e => e.Arguments);
		return exit.Value is null ? values : values.Prepend(exit.Value);
	}

	/// <summary>
	/// Lists all values that are read from memory, the inner ones first.
	/// </summary>
	private void FindLoads(Term term, HashSet<Term> visited)
	{
		if (!visited.Add(term))
		{
			return;
		}
		foreach (Term operand in TermLeaves.GetOperands(term))
		{
			FindLoads(operand, visited);
		}
		if (term.Kind is TermKind.Load)
		{
			loads.Add(term);
		}
	}
}
