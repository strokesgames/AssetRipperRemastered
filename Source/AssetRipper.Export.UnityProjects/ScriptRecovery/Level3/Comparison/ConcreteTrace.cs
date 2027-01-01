using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Comparison;

/// <summary>
/// What other code can see of a body that runs in one particular state.
/// </summary>
internal static class ConcreteTrace
{
	/// <summary>
	/// Lists the calls with their arguments and the memory they find, the new objects, and how the method ends.
	/// </summary>
	/// <remarks>
	/// Class initializations and barriers are not part of it. Only the comparison of terms looks at them.
	/// </remarks>
	/// <param name="values">The state.</param>
	/// <param name="method">The method.</param>
	/// <param name="effects">What the body has done.</param>
	/// <param name="exit">How it has ended, or null if it was stopped.</param>
	/// <param name="thrown">The effects whose exceptions the body has caught, or null if there are none.</param>
	public static List<string> Create(ConcreteValues values, ManagedMethod method, IReadOnlyList<Effect> effects, IlExit? exit, IReadOnlySet<Effect>? thrown = null)
	{
		List<string> result = [];
		SortedDictionary<string, string> changes = new(StringComparer.Ordinal);
		int calls = 0;
		foreach (Effect effect in effects)
		{
			if (thrown is not null && thrown.Contains(effect) && effect.Kind is not (EffectKind.Call or EffectKind.VirtualCall))
			{
				result.Add($"throws {(effect.Kind is EffectKind.NullCheck ? RuntimeException.NullReference : effect.Exception)}{Describe(changes)}");
				changes.Clear();
				continue;
			}
			switch (effect.Kind)
			{
				case EffectKind.Store:
					string place = values.Locate(effect.Arguments[0]);
					if (place.StartsWith("variable", StringComparison.Ordinal))
					{
						break;
					}
					UInt128 value = values.Evaluate(effect.Arguments[1]);
					changes[place] = $"{value:x}";
					if (value == values.ReadUnchanged(place, calls, effect.Type!))
					{
						// Nobody can see that the same value was stored again.
						changes.Remove(place);
					}
					break;
				case EffectKind.Call or EffectKind.VirtualCall:
					IEnumerable<string> arguments = effect.Arguments.Select((a, i) => values.Describe(a, effect.Method!.ArgumentTypes[i]));
					result.Add($"{effect.Kind} {effect.Method}: {string.Join(", ", arguments)}{Describe(changes)}");
					changes.Clear();
					calls++;
					break;
				case EffectKind.Allocate:
					result.Add($"new {effect.Type}");
					break;
				case EffectKind.AllocateArray:
					result.Add($"new {effect.Type}[{values.Evaluate(effect.Arguments[0])}]");
					break;
				case EffectKind.Box:
					result.Add($"box {effect.Type} {values.Describe(effect.Arguments[0], effect.Type!)}");
					break;
				case EffectKind.NullCheck when values.Evaluate(effect.Arguments[0]) == UInt128.Zero:
					result.Add($"throws {RuntimeException.NullReference}{Describe(changes)}");
					return result;
				case EffectKind.ThrowIf when values.Evaluate(effect.Arguments[0]) != UInt128.Zero:
					result.Add($"throws {effect.Exception}{Describe(changes)}");
					return result;
			}
		}
		if (exit is null)
		{
			return result;
		}
		string ending = exit.Kind is IlExitKind.Throw ? $"throws {values.Evaluate(exit.Value!):x}"
			: exit.Kind is IlExitKind.Rethrow ? $"passes on {values.Evaluate(exit.Value!):x}"
			: exit.Value is null ? "returns"
			: $"returns {values.Describe(exit.Value, method.ReturnType)}";
		result.Add(ending + Describe(changes));
		return result;
	}

	private static string Describe(SortedDictionary<string, string> changes)
	{
		return changes.Count == 0 ? "" : $" with {string.Join(", ", changes.Select(c => $"{c.Key} = {c.Value}"))}";
	}
}
