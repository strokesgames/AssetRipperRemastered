using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emit;

/// <summary>
/// Writes what a method does as text, so that methods of two different assemblies can be compared.
/// </summary>
internal static class MeaningText
{
	/// <summary>
	/// One line per effect and one for the result.
	/// </summary>
	public static string Describe(LiftedMethod method)
	{
		LiftedBlock block = method.Blocks[0];
		return string.Join('\n', block.Effects
			.Where(e => !IsDefaultValue(method.Method, e))
			.Select(e => $"{e.Kind} {e.Type} {e.Method} {e.Exception} ({string.Join(", ", e.Arguments.Select(Describe))})")
			.Append($"returns {(block.Exit.Value is { } value ? Describe(value) : "nothing")}"));
	}

	/// <summary>
	/// Whether a constructor gives a field the value that it already has. Newer compilers leave that out.
	/// </summary>
	private static bool IsDefaultValue(ManagedMethod method, Effect effect)
	{
		return method.IsInstanceConstructor && effect.Kind is EffectKind.Store && effect.Arguments[1].IsZero;
	}

	private static string Describe(Term term)
	{
		IEnumerable<string> arguments = term.Arguments.Select((a, i) => term.Factors.IsEmpty ? Describe(a) : $"{term.Factors[i]} * {Describe(a)}");
		if (term.Kind is TermKind.Linear or TermKind.Multiply or TermKind.And or TermKind.Or or TermKind.Xor or TermKind.Equal or TermKind.FloatAdd or TermKind.FloatMultiply or TermKind.FloatEqual)
		{
			// The order of these operands is that of their creation, which is not the same in two factories.
			arguments = arguments.Order(StringComparer.Ordinal);
		}
		return $"{term.Kind}:{term.Width}[{term.Value} {term.Tag}]({string.Join(", ", arguments)})";
	}
}
