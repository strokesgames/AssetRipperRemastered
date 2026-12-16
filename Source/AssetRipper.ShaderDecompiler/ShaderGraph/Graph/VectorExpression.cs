using AssetRipper.ShaderDecompiler.ShaderGraph.Expressions;

namespace AssetRipper.ShaderDecompiler.ShaderGraph.Graph;

/// <summary>
/// The kind of a <see cref="VectorExpression"/>.
/// </summary>
internal enum VectorKind
{
	/// <summary>A constant vector.</summary>
	Constant,
	/// <summary>Some components of one input, such as <c>_BaseColor.xyz</c>.</summary>
	Source,
	/// <summary>Some channels of one texture sample.</summary>
	Sample,
	/// <summary>A component-wise operation, see <see cref="VectorExpression.Op"/>.</summary>
	Operation,
	/// <summary>A dot product; one component.</summary>
	Dot,
	/// <summary>A normalized vector.</summary>
	Normalize,
	/// <summary>Scalars put together into a vector.</summary>
	Combine,
}

/// <summary>
/// The kind-specific fields of a <see cref="VectorExpression"/>.
/// </summary>
/// <param name="Op">The operation of an operation.</param>
/// <param name="Relation">The relation of a comparison.</param>
/// <param name="Values">The values of a constant.</param>
/// <param name="Source">The input of a source.</param>
/// <param name="Components">The components of a source or the channels of a sample.</param>
/// <param name="Texture">The texture of a sample.</param>
/// <param name="IntegerBits">The bits of an <see cref="SgOp.IntegerConstant"/> operation.</param>
/// <param name="IsIntegerComparison">Whether a comparison compares integer patterns.</param>
/// <param name="IsUnsignedComparison">Whether an integer comparison compares unsigned values.</param>
internal readonly record struct VectorExpressionData(
	SgOp Op = SgOp.Constant,
	SgCompare Relation = SgCompare.Equal,
	float[]? Values = null,
	SgSource Source = default,
	int[]? Components = null,
	SgTexture? Texture = null,
	uint IntegerBits = 0,
	bool IsIntegerComparison = false,
	bool IsUnsignedComparison = false);

/// <summary>
/// A vector computation regrouped from the per-component <see cref="SgExpression"/> lanes, which is the granularity of graph
/// nodes and HLSL.
/// </summary>
/// <remarks>
/// Instances are interned by <see cref="Vectorizer"/>, so reference equality is structural equality. An operation's operands
/// either have its width or width 1, which broadcasts.
/// </remarks>
internal sealed class VectorExpression
{
	internal VectorExpression(int id, VectorKind kind, int width, VectorExpression[] children, VectorExpressionData data)
	{
		Id = id;
		Kind = kind;
		Width = width;
		Children = children;
		Op = data.Op;
		Relation = data.Relation;
		Values = data.Values ?? [];
		Source = data.Source;
		Components = data.Components ?? [];
		Texture = data.Texture;
		IntegerBits = data.IntegerBits;
		IsIntegerComparison = data.IsIntegerComparison;
		IsUnsignedComparison = data.IsUnsignedComparison;
	}

	/// <summary>
	/// The bits of an <see cref="SgOp.IntegerConstant"/> operation, which is always one component.
	/// </summary>
	public uint IntegerBits { get; }

	/// <summary>
	/// Whether a comparison compares integer patterns rather than floats.
	/// </summary>
	public bool IsIntegerComparison { get; }

	/// <summary>
	/// Whether an integer comparison compares unsigned values.
	/// </summary>
	public bool IsUnsignedComparison { get; }

	/// <summary>
	/// The creation number.
	/// </summary>
	public int Id { get; }

	/// <summary>
	/// The kind.
	/// </summary>
	public VectorKind Kind { get; }

	/// <summary>
	/// The number of components.
	/// </summary>
	public int Width { get; }

	/// <summary>
	/// The operands. For samples: the coordinates, then the bias, level or gradients.
	/// </summary>
	public VectorExpression[] Children { get; }

	/// <summary>
	/// The operation of an <see cref="VectorKind.Operation"/>.
	/// </summary>
	public SgOp Op { get; }

	/// <summary>
	/// The relation of a comparison operation.
	/// </summary>
	public SgCompare Relation { get; }

	/// <summary>
	/// The values of a constant.
	/// </summary>
	public float[] Values { get; }

	/// <summary>
	/// The input of a source: kind and name; the component of the <see cref="SgSource"/> is unused.
	/// </summary>
	public SgSource Source { get; }

	/// <summary>
	/// The components of a source or the channels of a sample.
	/// </summary>
	public int[] Components { get; }

	/// <summary>
	/// The texture of a sample.
	/// </summary>
	public SgTexture? Texture { get; }

	/// <summary>
	/// For a sample, the index of the first child after the coordinates (and the array index of a 2D array sample).
	/// </summary>
	public int SampleExtraStart => Texture is { Dimension: 5 } && Children.Length > 1 ? 2 : 1;

	/// <summary>
	/// Whether this is a constant whose components all equal <paramref name="value"/>.
	/// </summary>
	public bool IsConstant(float value)
	{
		return Kind == VectorKind.Constant && Values.All(v => v == value);
	}

	/// <inheritdoc/>
	public override string ToString()
	{
		return Kind switch
		{
			VectorKind.Constant => $"({string.Join(", ", Values)})",
			VectorKind.Source => $"{Source.Name}.{Swizzle(Components)}",
			VectorKind.Sample => $"{Texture!.Name}({string.Join(", ", Children.Select(c => c.ToString()))}).{Swizzle(Components)}",
			VectorKind.Operation => $"{Op}({string.Join(", ", Children.Select(c => c.ToString()))})",
			_ => $"{Kind}({string.Join(", ", Children.Select(c => c.ToString()))})",
		};
	}

	/// <summary>
	/// The swizzle letters of <paramref name="components"/>.
	/// </summary>
	public static string Swizzle(int[] components)
	{
		return new([.. components.Select(c => "xyzw"[c & 3])]);
	}
}
