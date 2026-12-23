using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// Follows new arrays that are filled by statements of their own, to see whether the source can create each with one expression.
/// </summary>
/// <remarks>
/// The decompiler writes <c>new T[] { ... }</c> if the elements get their values in order, none is left out, and nothing uses the array
/// before that. Only then can such statements stand where C# wants an expression.
/// </remarks>
internal sealed class NewArrays
{
	private readonly HashSet<Term> all = [];
	private readonly Dictionary<Term, (UInt128 Length, UInt128 Filled)> open = [];

	/// <summary>
	/// Whether every array has been filled, or left empty, and used exactly once.
	/// </summary>
	public bool AreUsed => open.Count == 0;

	/// <summary>
	/// Whether an effect creates an array or fills one of these.
	/// </summary>
	public bool IsPartOfOne(Effect effect)
	{
		return effect.Kind is EffectKind.AllocateArray
			|| (effect is { Kind: EffectKind.Store, Arguments: [{ Kind: TermKind.ElementAddress } address, _] } && all.Contains(address.Arguments[0]))
			|| (IsInitialization(effect) && all.Contains(effect.Arguments[0]));
	}

	/// <summary>
	/// Follows an effect.
	/// </summary>
	/// <returns>Whether it is possible inside or before an expression.</returns>
	public bool TryFollow(Effect effect)
	{
		switch (effect)
		{
			case { Kind: EffectKind.AllocateArray, Result: { } array, Arguments: [{ IsConstant: true } length] }:
				all.Add(array);
				open.Add(array, (length.Value, UInt128.Zero));
				return true;
			case { Kind: EffectKind.Store, Arguments: [{ Kind: TermKind.ElementAddress, Arguments: [Term array, Term index] }, Term value] } when open.TryGetValue(array, out (UInt128 Length, UInt128 Filled) state):
				open[array] = (state.Length, state.Filled + UInt128.One);
				return index.IsConstant && index.Value == state.Filled && TryUse(value);
			case { Arguments: [Term array, ..] } when IsInitialization(effect) && open.TryGetValue(array, out (UInt128 Length, UInt128 Filled) state):
				open[array] = (state.Length, state.Length);
				return state.Filled == UInt128.Zero;
			case { Kind: EffectKind.ThrowIf or EffectKind.NullCheck }:
				return true;
			default:
				return effect.Arguments.All(TryUse);
		}
	}

	private bool TryUse(Term value)
	{
		if (all.Contains(value))
		{
			// An array without any value, such as new int[6], is an expression, too.
			return open.Remove(value, out (UInt128 Length, UInt128 Filled) state) && (state.Filled == state.Length || state.Filled == UInt128.Zero);
		}
		foreach (Term operand in TermLeaves.GetOperands(value).ToArray())
		{
			if (!TryUse(operand))
			{
				return false;
			}
		}
		return true;
	}

	private static bool IsInitialization(Effect effect)
	{
		return effect is { Kind: EffectKind.Call, Method.Definition: { Name.Value: ObjectExpressions.ArrayInitializer, DeclaringType.Name.Value: "RuntimeHelpers" } };
	}
}
