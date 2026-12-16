using AssetRipper.ShaderDecompiler.ShaderGraph.Expressions;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;

namespace AssetRipper.ShaderDecompiler.ShaderGraph.Graph;

/// <summary>
/// Regroups the per-component lanes of a value into <see cref="VectorExpression"/>s.
/// </summary>
/// <remarks>
/// Lanes that apply the same operation to the same inputs in different components (<c>a.x * b.x</c>, <c>a.y * b.y</c>) become
/// one vector operation (<c>a.xy * b.xy</c>). Lanes that are the same node become a scalar that broadcasts. Sums of
/// component-wise products become dot products and <c>v * rsqrt(dot(v, v))</c> becomes a normalization. Lanes that have
/// nothing in common are combined from scalars.
/// </remarks>
/// <param name="factory">The factory the lanes were created with.</param>
internal sealed class Vectorizer(SgExpressionFactory factory)
{
	private readonly Dictionary<string, VectorExpression> interned = new(StringComparer.Ordinal);
	private readonly Dictionary<SgExpression, VectorExpression> scalars = [];
	private int nextId;

	/// <summary>
	/// The vector of <paramref name="lanes"/>.
	/// </summary>
	public VectorExpression Vectorize(IReadOnlyList<SgExpression> lanes)
	{
		// Deep expressions throw a catchable exception here instead of overflowing the stack, which would end the export.
		RuntimeHelpers.EnsureSufficientExecutionStack();
		if (lanes.Count == 1 || lanes.All(l => ReferenceEquals(l, lanes[0])))
		{
			return Scalar(lanes[0]);
		}
		if (lanes.All(l => l.Op == SgOp.Constant))
		{
			return Constant([.. lanes.Select(l => l.Value)]);
		}
		SgExpression first = lanes[0];
		if (lanes.All(l => l.Op == SgOp.Source && l.Source.Kind == first.Source.Kind && string.Equals(l.Source.Name, first.Source.Name, StringComparison.Ordinal)))
		{
			return Source(first.Source, [.. lanes.Select(l => l.Source.Component)]);
		}
		if (lanes.All(l => l.Op == SgOp.Sample && l.Texture == first.Texture && l.Children.SequenceEqual(first.Children)))
		{
			return Sample(first, [.. lanes.Select(l => l.Channel)]);
		}
		if (SgExpressionQueries.TryMatchNormalize(lanes, factory, out SgExpression[]? inner))
		{
			VectorExpression vector = Vectorize(inner);
			if (vector.Kind != VectorKind.Combine)
			{
				return Intern(VectorKind.Normalize, lanes.Count, [vector], $"n|{vector.Id}");
			}
		}
		if (lanes.All(l => l.Op == first.Op && l.Op is not (SgOp.Constant or SgOp.Source or SgOp.Sample or SgOp.Unknown or SgOp.IntegerConstant)
			&& l.Children.Length == first.Children.Length && l.Relation == first.Relation
			&& l.IsIntegerComparison == first.IsIntegerComparison && l.IsUnsignedComparison == first.IsUnsignedComparison))
		{
			SgExpression[][] aligned = Align(lanes);
			VectorExpression[] children = new VectorExpression[first.Children.Length];
			bool clean = true;
			for (int c = 0; c < children.Length; c++)
			{
				children[c] = Vectorize([.. aligned.Select(l => l[c])]);
				clean &= children[c].Kind != VectorKind.Combine;
			}
			if (clean)
			{
				return Operation(first.Op, first.Relation, lanes.Count, children, comparison: (first.IsIntegerComparison, first.IsUnsignedComparison));
			}
		}
		VectorExpression[] scalars = [.. lanes.Select(Scalar)];
		return Intern(VectorKind.Combine, lanes.Count, scalars, "k");
	}

	/// <summary>
	/// The one-component expression of <paramref name="expression"/>.
	/// </summary>
	/// <remarks>
	/// Memoized per node: the lanes share subexpressions, and walking them as a tree takes time exponential in the sharing.
	/// </remarks>
	public VectorExpression Scalar(SgExpression expression)
	{
		if (scalars.TryGetValue(expression, out VectorExpression? known))
		{
			return known;
		}
		RuntimeHelpers.EnsureSufficientExecutionStack();
		VectorExpression result = CreateScalar(expression);
		scalars[expression] = result;
		return result;
	}

	private VectorExpression CreateScalar(SgExpression expression)
	{
		switch (expression.Op)
		{
			case SgOp.Constant:
				return Constant([expression.Value]);
			case SgOp.Source:
				return Source(expression.Source, [expression.Source.Component]);
			case SgOp.Sample:
				return Sample(expression, [expression.Channel]);
			case SgOp.Add when TryDot(expression, out VectorExpression? dot):
				return dot;
			case SgOp.IntegerConstant:
				return Operation(SgOp.IntegerConstant, SgCompare.Equal, 1, [], expression.Bits.ToString(CultureInfo.InvariantCulture), bits: expression.Bits);
		}
		VectorExpression[] children = [.. expression.Children.Select(Scalar)];
		return Operation(expression.Op, expression.Relation, 1, children, expression.Op == SgOp.Unknown ? expression.Reason + expression.Id.ToString(CultureInfo.InvariantCulture) : null,
			comparison: (expression.IsIntegerComparison, expression.IsUnsignedComparison));
	}

	/// <summary>
	/// A constant vector.
	/// </summary>
	public VectorExpression Constant(float[] values)
	{
		string key = $"c|{string.Join(",", values.Select(v => BitConverter.SingleToInt32Bits(v).ToString(CultureInfo.InvariantCulture)))}";
		return Intern(VectorKind.Constant, values.Length, [], key, values: values);
	}

	/// <summary>
	/// Components of one input.
	/// </summary>
	public VectorExpression Source(SgSource source, int[] components)
	{
		SgSource normalized = source with { Component = 0 };
		string key = $"s|{normalized.Kind}|{normalized.Name}|{string.Join(",", components)}";
		return Intern(VectorKind.Source, components.Length, [], key, source: normalized, components: components);
	}

	/// <summary>
	/// A component-wise operation.
	/// </summary>
	/// <param name="op">The operation.</param>
	/// <param name="relation">The relation of a comparison.</param>
	/// <param name="width">The number of components.</param>
	/// <param name="children">The operands.</param>
	/// <param name="tag">Text that tells apart operations with the same operands, such as the bits of an integer constant.</param>
	/// <param name="bits">The bits of an <see cref="SgOp.IntegerConstant"/>.</param>
	/// <param name="comparison">Whether a comparison compares integer patterns, and whether it compares them as unsigned values.</param>
	public VectorExpression Operation(SgOp op, SgCompare relation, int width, VectorExpression[] children, string? tag = null, uint bits = 0,
		(bool Integer, bool Unsigned) comparison = default)
	{
		StringBuilder key = new();
		key.Append($"o|{op}|{relation}|{width.ToString(CultureInfo.InvariantCulture)}|{tag}");
		if (comparison.Integer)
		{
			// Only integer comparisons carry the flags, so the keys of every other operation stay as they were.
			key.Append(comparison.Unsigned ? "|iu" : "|i");
		}
		foreach (VectorExpression child in children)
		{
			key.Append('|').Append(child.Id.ToString(CultureInfo.InvariantCulture));
		}
		return Intern(VectorKind.Operation, width, children, key.ToString(), op: op, relation: relation, bits: bits, comparison: comparison);
	}

	private VectorExpression Sample(SgExpression sample, int[] channels)
	{
		SgTexture texture = sample.Texture!;
		SgExpression[] coordinates = sample.Coordinates.ToArray();
		// A 2D array sample addresses with (u, v, index); the graph's sample node takes the UV and the index separately.
		List<VectorExpression> children = texture.Dimension == 5 && coordinates.Length == 3
			? [Vectorize(coordinates[..2]), Scalar(coordinates[2])]
			: [Vectorize(coordinates)];
		SgExpression[] extra = sample.Children[texture.CoordinateCount..];
		if (texture.Kind == SgSampleKind.Gradient)
		{
			int half = extra.Length / 2;
			children.Add(Vectorize(extra[..half]));
			children.Add(Vectorize(extra[half..]));
		}
		else if (extra.Length > 0)
		{
			children.Add(Scalar(extra[0]));
		}
		StringBuilder key = new();
		key.Append($"t|{texture.Name}|{texture.Sampler}|{texture.Kind}|{texture.Dimension.ToString(CultureInfo.InvariantCulture)}|{string.Join(",", channels)}");
		foreach (VectorExpression child in children)
		{
			key.Append('|').Append(child.Id.ToString(CultureInfo.InvariantCulture));
		}
		return Intern(VectorKind.Sample, channels.Length, [.. children], key.ToString(), texture: texture, components: channels);
	}

	/// <summary>
	/// Recognizes <c>a.x * b.x + a.y * b.y + ...</c> as <c>dot(a, b)</c>.
	/// </summary>
	private bool TryDot(SgExpression sum, [NotNullWhen(true)] out VectorExpression? dot)
	{
		dot = null;
		if (sum.Children.Length is < 2 or > 4 || sum.Children.Any(t => t.Op != SgOp.Multiply || t.Children.Length != 2 || t.Children.Any(c => c.Op == SgOp.Constant)))
		{
			return false;
		}
		SgExpression[][] terms = Align(sum.Children);
		VectorExpression left = Vectorize([.. terms.Select(t => t[0])]);
		VectorExpression right = Vectorize([.. terms.Select(t => t[1])]);
		if (left.Kind == VectorKind.Combine || right.Kind == VectorKind.Combine || left.Width != sum.Children.Length || right.Width != sum.Children.Length)
		{
			return false;
		}
		dot = Intern(VectorKind.Dot, 1, [left, right], "d");
		return true;
	}

	/// <summary>
	/// Orders the operands of each lane like those of the first lane: operands of commutative operations are matched by shape,
	/// because equal-shaped operands can be sorted differently in different lanes.
	/// </summary>
	private static SgExpression[][] Align(IReadOnlyList<SgExpression> lanes)
	{
		SgExpression[][] result = new SgExpression[lanes.Count][];
		result[0] = lanes[0].Children;
		bool commutative = lanes[0].Op is SgOp.Add or SgOp.Multiply or SgOp.Minimum or SgOp.Maximum or SgOp.And or SgOp.Or;
		for (int i = 1; i < lanes.Count; i++)
		{
			SgExpression[] children = lanes[i].Children;
			if (!commutative)
			{
				result[i] = children;
				continue;
			}
			SgExpression[] ordered = new SgExpression[children.Length];
			bool[] used = new bool[children.Length];
			for (int c = 0; c < ordered.Length; c++)
			{
				string shape = result[0][c].Shape;
				int match = -1;
				for (int k = 0; k < children.Length; k++)
				{
					if (!used[k] && string.Equals(children[k].Shape, shape, StringComparison.Ordinal))
					{
						match = k;
						break;
					}
				}
				if (match < 0)
				{
					return [.. lanes.Select(l => l.Children)];
				}
				used[match] = true;
				ordered[c] = children[match];
			}
			result[i] = ordered;
		}
		return result;
	}

	private VectorExpression Intern(VectorKind kind, int width, VectorExpression[] children, string key, float[]? values = null, SgSource source = default,
		int[]? components = null, SgTexture? texture = null, SgOp op = SgOp.Constant, SgCompare relation = SgCompare.Equal, uint bits = 0,
		(bool Integer, bool Unsigned) comparison = default)
	{
		string fullKey = kind == VectorKind.Operation || kind == VectorKind.Constant || kind == VectorKind.Source || kind == VectorKind.Sample
			? key
			: $"{kind}|{width.ToString(CultureInfo.InvariantCulture)}|{key}|{string.Join(",", children.Select(c => c.Id))}";
		if (!interned.TryGetValue(fullKey, out VectorExpression? existing))
		{
			existing = new VectorExpression(nextId++, kind, width, children, new VectorExpressionData(op, relation, values, source, components, texture, bits, comparison.Integer, comparison.Unsigned));
			interned.Add(fullKey, existing);
		}
		return existing;
	}
}
