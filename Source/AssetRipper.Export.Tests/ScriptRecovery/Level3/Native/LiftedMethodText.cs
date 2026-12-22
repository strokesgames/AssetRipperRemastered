using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Native;

/// <summary>
/// Writes the meaning of a method as text, one line for each effect and each end of a block.
/// </summary>
internal static class LiftedMethodText
{
	public static string Create(LiftedMethod method)
	{
		return string.Join('\n', method.Blocks.SelectMany(Describe));
	}

	private static IEnumerable<string> Describe(LiftedBlock block)
	{
		string parameters = string.Join(", ", block.Parameters.Select(p => $"{p}:{p.Width} {p.Type?.ToString() ?? "?"}"));
		string facts = string.Join(", ", block.KnownNonNull.Select(t => t.ToString()).Order(StringComparer.Ordinal).Concat(block.InitializedClasses.Select(t => t.ToString())));
		yield return $"{block.Index}({parameters}) [{facts}]";
		foreach (Effect effect in block.Effects)
		{
			yield return $"  {effect}";
		}
		string edges = string.Join("", block.Exit.Edges.Select(e => $" -> {e.Target}({string.Join(", ", e.Arguments)})"));
		yield return $"  {block.Exit.Kind} {block.Exit.Value}{edges}";
	}
}
