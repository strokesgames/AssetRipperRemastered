using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// Gives each field its own call if several fields get the same value where they are declared.
/// </summary>
/// <remarks>
/// For <c>Vector3 from = Vector3.zero; Vector3 to = Vector3.zero;</c>, the machine code reads the value once, and so there is one call for
/// both. That needs a variable, which C# does not have between the fields of a class. The call has no arguments and only computes a value,
/// so another one gives the same value and does nothing else.
/// </remarks>
internal static class InitializerCopies
{
	/// <summary>
	/// Copies such calls in a constructor, as far as they are before the call of the base constructor.
	/// </summary>
	/// <returns>The method itself if there are none.</returns>
	public static LiftedMethod Apply(LiftedMethod method)
	{
		if (!method.Method.IsInstanceConstructor || method.Method.Owner.Kind is not ManagedTypeKind.Reference)
		{
			return method;
		}
		LiftedBlock block = method.Blocks[0];
		int end = Enumerable.Range(0, block.Effects.Length).FirstOrDefault(i => block.Effects[i] is { Kind: EffectKind.Call, Method.IsInstanceConstructor: true } call && VirtualMethods.IsThis(method.Method, call.Arguments[0]), -1);
		HashSet<Term> shared = [.. block.Effects.Take(int.Max(end, 0)).Where(IsPureValue).Select(e => TermLeaves.Unwrap(e.Result!)).Where(r => FindUsers(block, r).Distinct().Count() > 1)];
		return shared.Count == 0 ? method : new LiftedMethod(method.Method, method.Terms, method.Variables, method.Blocks.SetItem(0, Copy(method.Terms, block, shared)), method.Types);
	}

	private static bool IsPureValue(Effect effect)
	{
		return effect is { Kind: EffectKind.Call, Evidence: CalleeEvidence.InlinedValue, Arguments.IsEmpty: true, Result: not null };
	}

	/// <summary>
	/// The fields of the object, or the effects, that use a value. The parts of a structure belong to one field.
	/// </summary>
	private static IEnumerable<object> FindUsers(LiftedBlock block, Term value)
	{
		return block.Effects.Where(e => e.Arguments.Any(a => TermSearch.Mentions(a, value))).Select(GetUser);
	}

	private static object GetUser(Effect effect)
	{
		if (effect.Kind is not EffectKind.Store)
		{
			return effect;
		}
		Term address = effect.Arguments[0];
		while (address is { Kind: TermKind.FieldAddress, Tag: ManagedField { Owner.Kind: ManagedTypeKind.Struct }, Arguments: [Term structure] })
		{
			address = structure;
		}
		return address;
	}

	/// <summary>
	/// Repeats the block with a call right before everything that uses its value.
	/// </summary>
	private static LiftedBlock Copy(TermFactory terms, LiftedBlock block, HashSet<Term> shared)
	{
		EffectRecorder original = new(terms, block.Index, block.KnownNonNull, block.InitializedClasses, block.KnownConditions);
		EffectRecorder changed = new(terms, block.Index, block.KnownNonNull, block.InitializedClasses, block.KnownConditions);
		Dictionary<Term, Term> values = [];
		Dictionary<Term, (Effect Call, object? User)> calls = [];
		foreach (Effect effect in block.Effects)
		{
			Term? result = EffectRepetition.Repeat(original, effect, effect.Arguments);
			if (result is not null && shared.Contains(TermLeaves.Unwrap(result)))
			{
				calls.Add(TermLeaves.Unwrap(result), (effect, null));
				continue;
			}
			foreach (Term value in calls.Keys.Where(v => effect.Arguments.Any(a => TermSearch.Mentions(a, v))).OrderBy(v => v.Id).ToArray())
			{
				if (!Equals(calls[value].User, GetUser(effect)))
				{
					calls[value] = calls[value] with { User = GetUser(effect) };
					values[value] = TermLeaves.Unwrap(EffectRepetition.Repeat(changed, calls[value].Call, [])!);
				}
			}
			Term? here = EffectRepetition.Repeat(changed, effect, [.. effect.Arguments.Select(a => terms.Substitute(a, values))]);
			if (result is not null)
			{
				values[TermLeaves.Unwrap(result)] = TermLeaves.Unwrap(here!);
			}
		}
		BlockExit exit = BlockReplay.Create(block.Exit.Kind, block.Exit.Value is null ? null : terms.Substitute(block.Exit.Value, values), [.. block.Exit.Edges.Select(e => e with { Arguments = [.. e.Arguments.Select(a => terms.Substitute(a, values))] })]);
		return new LiftedBlock(block.Index, block.Address, block.Parameters, block.KnownNonNull, block.InitializedClasses, [.. changed.Effects], exit, block.KnownConditions) { Exception = block.Exception, Handler = block.Handler };
	}
}
