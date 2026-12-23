using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// Finds out whether an <c>out</c> parameter has a value at some place in a method.
/// </summary>
/// <remarks>
/// C# calls no method of such a parameter before that. <c>rotation.SetLookRotation(view);</c> and <c>rotation = Quaternion.LookRotation(view);</c>
/// can be the same code, but only the second one can come first. This only helps to choose: <see cref="OutParameterRules"/> decides.
/// </remarks>
internal static class OutParameterStores
{
	/// <summary>
	/// Whether the source can make a call at a place, as far as its arguments are <c>out</c> parameters of the caller.
	/// </summary>
	/// <param name="method">The caller.</param>
	/// <param name="callee">The method that is called.</param>
	/// <param name="arguments">What it gets.</param>
	/// <param name="block">The number of the block with the call.</param>
	/// <param name="effect">The number of the effect before which the call is.</param>
	public static bool CanPass(LiftedMethod method, ManagedMethod callee, ImmutableArray<Term> arguments, int block, int effect)
	{
		for (int i = 0; i < arguments.Length; i++)
		{
			if (callee.ArgumentTypes[i] is { Kind: ManagedTypeKind.ByReference } && IsOutParameter(method.Method, arguments[i]) && !ParameterRules.IsAssignedFirst(callee, i)
				&& !HasValue(method, arguments[i], block, effect))
			{
				return false;
			}
		}
		return true;
	}

	/// <summary>
	/// Whether an address is that of an <c>out</c> parameter of a method, as a whole.
	/// </summary>
	public static bool IsOutParameter(ManagedMethod method, Term address)
	{
		return address.Kind is TermKind.Argument && (int)address.Value is int number && !(method.HasThis && number == 0) && ParameterRules.IsAssignedFirst(method, number);
	}

	private static bool HasValue(LiftedMethod method, Term parameter, int block, int effect)
	{
		ManagedType type = method.Method.ArgumentTypes[(int)parameter.Value].ElementType!;
		IEnumerable<Term> places = type.Kind is ManagedTypeKind.Struct && method.Types?.GetLeaves(type) is { } leaves
			? leaves.Select(l => StructureExpressions.GetAddress(method.Terms, parameter, l.Path))
			: [parameter];
		return places.All(p => IsStoredBefore(method, parameter, p, block, effect));
	}

	/// <summary>
	/// Whether every way to an effect goes through a store to a place, or through a call that gives the parameter a value.
	/// </summary>
	private static bool IsStoredBefore(LiftedMethod method, Term parameter, Term place, int block, int effect)
	{
		if (method.Blocks[block].Effects.Take(effect).Any(IsStore))
		{
			return true;
		}
		HashSet<int> visited = [0];
		Stack<int> open = new([0]);
		while (open.TryPop(out int index))
		{
			if (index == block)
			{
				return false;
			}
			LiftedBlock current = method.Blocks[index];
			if (current.Handler is { } handler && visited.Add(handler.Target))
			{
				open.Push(handler.Target);
			}
			if (current.Effects.Any(IsStore))
			{
				continue;
			}
			foreach (BlockEdge edge in current.Exit.Edges)
			{
				if (visited.Add(edge.Target))
				{
					open.Push(edge.Target);
				}
			}
		}
		return true;

		bool IsStore(Effect candidate)
		{
			return candidate.Kind is EffectKind.Store
				? candidate.Arguments[0] == place
				: candidate.Method is { } callee && Enumerable.Range(0, candidate.Arguments.Length).Any(i => candidate.Arguments[i] == parameter && ParameterRules.IsAssignedFirst(callee, i));
		}
	}
}
