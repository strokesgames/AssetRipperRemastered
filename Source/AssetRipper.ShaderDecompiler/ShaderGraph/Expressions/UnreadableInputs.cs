using System.Globalization;

namespace AssetRipper.ShaderDecompiler.ShaderGraph.Expressions;

/// <summary>
/// Names the inputs that keep a recovered value out of the graph, so the report says what a block read instead of only that it
/// could not be rebuilt.
/// </summary>
internal static class UnreadableInputs
{
	/// <summary>
	/// The number of inputs named before the rest are only counted.
	/// </summary>
	private const int MaxNamed = 6;

	/// <summary>
	/// A short, sorted list of the leaves and samples of <paramref name="roots"/> that <paramref name="isReadable"/> rejects, such
	/// as <c>_MainLightColor, interpolator INTERP3, untracked value (loop)</c>, or an empty string when it rejects none.
	/// </summary>
	/// <param name="roots">The values.</param>
	/// <param name="isReadable">Decides one leaf (a source or an unknown value) or one sample by itself, without its operands.</param>
	public static string Describe(IEnumerable<SgExpression> roots, Func<SgExpression, bool> isReadable)
	{
		SortedSet<string> names = new(StringComparer.Ordinal);
		foreach (SgExpression node in SgExpressionQueries.Nodes(roots))
		{
			if ((node.Op is SgOp.Source or SgOp.Unknown or SgOp.Sample) && !isReadable(node))
			{
				names.Add(Name(node));
			}
		}
		if (names.Count <= MaxNamed)
		{
			return string.Join(", ", names);
		}
		int rest = names.Count - MaxNamed;
		return $"{string.Join(", ", names.Take(MaxNamed))} and {rest.ToString(CultureInfo.InvariantCulture)} more";
	}

	/// <summary>
	/// How the report names one input.
	/// </summary>
	public static string Name(SgExpression node)
	{
		return node.Op switch
		{
			SgOp.Unknown => $"untracked value ({node.Reason})",
			SgOp.Sample => $"texture {node.Texture!.Name}",
			_ => node.Source.Kind switch
			{
				SgSourceKind.Interpolator => $"interpolator {node.Source.Name}",
				SgSourceKind.Attribute => $"vertex input {node.Source.Name}",
				_ => node.Source.Name,
			},
		};
	}
}
