using System.Globalization;
using System.Text;

namespace AssetRipper.ShaderDecompiler.ShaderGraph.Expressions;

/// <summary>
/// The operation of an <see cref="SgExpression"/>.
/// </summary>
internal enum SgOp
{
	Constant,
	Source,
	Unknown,

	Add,
	Multiply,
	Negate,
	Divide,
	Reciprocal,
	SquareRoot,
	ReciprocalSquareRoot,
	Minimum,
	Maximum,
	Saturate,
	Absolute,
	Exponent2,
	Logarithm2,
	Sine,
	Cosine,
	Fraction,
	Floor,
	Ceiling,
	Round,
	Truncate,
	DdX,
	DdY,

	/// <summary>
	/// One channel of a texture sample.
	/// </summary>
	Sample,

	/// <summary>
	/// A comparison; the value is a boolean.
	/// </summary>
	Compare,
	And,
	Or,
	Not,

	/// <summary>
	/// <c>condition ? whenTrue : whenFalse</c>.
	/// </summary>
	Select,

	/// <summary>
	/// A 32-bit integer constant; the bits are <see cref="SgExpression.Bits"/>.
	/// </summary>
	IntegerConstant,

	/// <summary>
	/// Wrapping 32-bit addition (DXBC <c>iadd</c>).
	/// </summary>
	IntegerAdd,

	/// <summary>
	/// The low 32 bits of a product (DXBC <c>imul</c> and <c>umul</c>, which agree in their low bits).
	/// </summary>
	IntegerMultiply,

	/// <summary>
	/// Unsigned division; a divisor of 0 gives all bits set (DXBC <c>udiv</c>).
	/// </summary>
	UnsignedDivide,

	/// <summary>
	/// Unsigned remainder; a divisor of 0 gives all bits set (DXBC <c>udiv</c>).
	/// </summary>
	UnsignedRemainder,

	/// <summary>
	/// Signed minimum (DXBC <c>imin</c>).
	/// </summary>
	IntegerMinimum,

	/// <summary>
	/// Signed maximum (DXBC <c>imax</c>).
	/// </summary>
	IntegerMaximum,

	/// <summary>
	/// Unsigned minimum (DXBC <c>umin</c>).
	/// </summary>
	UnsignedMinimum,

	/// <summary>
	/// Unsigned maximum (DXBC <c>umax</c>).
	/// </summary>
	UnsignedMaximum,

	/// <summary>
	/// Shift left by the low five bits of the second operand (DXBC <c>ishl</c>).
	/// </summary>
	ShiftLeft,

	/// <summary>
	/// Arithmetic shift right by the low five bits of the second operand (DXBC <c>ishr</c>).
	/// </summary>
	ShiftRightArithmetic,

	/// <summary>
	/// Logical shift right by the low five bits of the second operand (DXBC <c>ushr</c>).
	/// </summary>
	ShiftRightLogical,

	/// <summary>
	/// Bitwise and of two values that are not both booleans.
	/// </summary>
	BitAnd,

	/// <summary>
	/// Bitwise or of two values that are not both booleans.
	/// </summary>
	BitOr,

	/// <summary>
	/// Bitwise exclusive or.
	/// </summary>
	BitXor,

	/// <summary>
	/// Bitwise complement of a value that is not a boolean.
	/// </summary>
	BitNot,

	/// <summary>
	/// Float to signed integer, rounding toward zero (DXBC <c>ftoi</c>).
	/// </summary>
	FloatToInt,

	/// <summary>
	/// Float to unsigned integer, rounding toward zero (DXBC <c>ftou</c>).
	/// </summary>
	FloatToUInt,

	/// <summary>
	/// Signed integer to float (DXBC <c>itof</c>).
	/// </summary>
	IntToFloat,

	/// <summary>
	/// Unsigned integer to float (DXBC <c>utof</c>).
	/// </summary>
	UIntToFloat,

	/// <summary>
	/// The low 16 bits as a half precision float, widened (DXBC <c>f16tof32</c>).
	/// </summary>
	HalfToFloat,

	/// <summary>
	/// A float rounded to half precision, in the low 16 bits (DXBC <c>f32tof16</c>).
	/// </summary>
	FloatToHalf,

	/// <summary>
	/// The number of set bits (DXBC <c>countbits</c>).
	/// </summary>
	CountBits,

	/// <summary>
	/// The bits in reverse order (DXBC <c>bfrev</c>).
	/// </summary>
	BitReverse,

	/// <summary>
	/// Unsigned bit field extract: width, offset, value (DXBC <c>ubfe</c>).
	/// </summary>
	BitFieldExtractUnsigned,

	/// <summary>
	/// Signed bit field extract: width, offset, value (DXBC <c>ibfe</c>).
	/// </summary>
	BitFieldExtractSigned,

	/// <summary>
	/// Bit field insert: width, offset, insert, base (DXBC <c>bfi</c>).
	/// </summary>
	BitFieldInsert,
}

/// <summary>
/// The relation tested by a <see cref="SgOp.Compare"/> expression.
/// </summary>
internal enum SgCompare
{
	Equal,
	NotEqual,
	Less,
	LessEqual,
	Greater,
	GreaterEqual,
}

/// <summary>
/// How a <see cref="SgOp.Sample"/> expression reads its texture.
/// </summary>
internal enum SgSampleKind
{
	/// <summary>Implicit level of detail.</summary>
	Sample,
	/// <summary>Implicit level of detail plus a bias; the bias is the last child.</summary>
	Bias,
	/// <summary>Explicit level of detail; the level is the last child.</summary>
	Level,
	/// <summary>Explicit gradients; the gradients follow the coordinates.</summary>
	Gradient,
}

/// <summary>
/// The texture a <see cref="SgOp.Sample"/> expression reads.
/// </summary>
/// <param name="Name">The texture name.</param>
/// <param name="Sampler">The sampler name.</param>
/// <param name="Kind">How the level of detail is chosen.</param>
/// <param name="CoordinateCount">The number of address components, such as 2 for a 2D texture.</param>
/// <param name="Dimension">The texture dimension: 2 for 2D, 3 for 3D, 4 for cube, 5 for 2D array.</param>
internal sealed record class SgTexture(string Name, string Sampler, SgSampleKind Kind, int CoordinateCount, int Dimension);

/// <summary>
/// The operation-specific fields of an <see cref="SgExpression"/>.
/// </summary>
/// <param name="Value">The value of a constant.</param>
/// <param name="Source">The source of a leaf.</param>
/// <param name="Reason">Why an unknown value could not be followed.</param>
/// <param name="Relation">The relation of a comparison.</param>
/// <param name="IsIntegerComparison">Whether a comparison compares integers.</param>
/// <param name="Texture">The texture of a sample.</param>
/// <param name="Channel">The channel of a sample.</param>
/// <param name="Bits">The bits of an integer constant.</param>
/// <param name="IsUnsignedComparison">Whether an integer comparison compares unsigned values.</param>
internal readonly record struct SgExpressionData(
	float Value = 0,
	SgSource Source = default,
	string? Reason = null,
	SgCompare Relation = SgCompare.Equal,
	bool IsIntegerComparison = false,
	SgTexture? Texture = null,
	int Channel = 0,
	uint Bits = 0,
	bool IsUnsignedComparison = false);

/// <summary>
/// One scalar of a recovered shader computation, as an immutable node of an interned expression graph.
/// </summary>
/// <remarks>
/// Nodes are only created by <see cref="SgExpressionFactory"/>, which keeps one instance per structure, so reference equality is
/// structural equality. Values are scalars because DXBC works per component; <see cref="Graph.Vectorizer"/> regroups them.
/// </remarks>
internal sealed class SgExpression
{
	internal SgExpression(int id, SgOp op, SgExpression[] children, SgExpressionData data)
	{
		Id = id;
		Op = op;
		Children = children;
		Value = data.Value;
		Source = data.Source;
		Reason = data.Reason ?? string.Empty;
		Relation = data.Relation;
		IsIntegerComparison = data.IsIntegerComparison;
		Texture = data.Texture;
		Channel = data.Channel;
		Bits = data.Bits;
		IsUnsignedComparison = data.IsUnsignedComparison;
	}

	/// <summary>
	/// The bits of an <see cref="SgOp.IntegerConstant"/>.
	/// </summary>
	public uint Bits { get; }

	/// <summary>
	/// Whether an integer comparison compares its operands as unsigned values; otherwise as signed ones.
	/// </summary>
	public bool IsUnsignedComparison { get; }

	/// <summary>
	/// Whether the value is a 32-bit integer pattern rather than a float: an integer constant or the result of an integer
	/// operation, or a select between such values.
	/// </summary>
	public bool IsInteger => SgIntegerOps.IsIntegerOp(Op) || (Op == SgOp.Select && Children[1].IsInteger && Children[2].IsInteger);

	/// <summary>
	/// The creation number, unique within one factory.
	/// </summary>
	public int Id { get; }

	/// <summary>
	/// The operation.
	/// </summary>
	public SgOp Op { get; }

	/// <summary>
	/// The operands, in a canonical order for commutative operations.
	/// </summary>
	public SgExpression[] Children { get; }

	/// <summary>
	/// The value of a constant.
	/// </summary>
	public float Value { get; }

	/// <summary>
	/// The source of a <see cref="SgOp.Source"/> leaf.
	/// </summary>
	public SgSource Source { get; }

	/// <summary>
	/// Why an <see cref="SgOp.Unknown"/> value could not be followed.
	/// </summary>
	public string Reason { get; }

	/// <summary>
	/// The relation of a comparison.
	/// </summary>
	public SgCompare Relation { get; }

	/// <summary>
	/// Whether a comparison compares integers.
	/// </summary>
	public bool IsIntegerComparison { get; }

	/// <summary>
	/// The texture of a sample.
	/// </summary>
	public SgTexture? Texture { get; }

	/// <summary>
	/// The channel of a sample.
	/// </summary>
	public int Channel { get; }

	/// <summary>
	/// The lane-independent description of the structure, used to align the lanes of a vector.
	/// </summary>
	public string Shape { get; internal set; } = string.Empty;

	/// <summary>
	/// The number of nodes in the tree below and including this one, counting shared nodes once per use.
	/// </summary>
	public int Size { get; internal set; } = 1;

	/// <summary>
	/// Whether the value is a boolean (a comparison or a logical combination of comparisons).
	/// </summary>
	public bool IsBoolean => Op is SgOp.Compare or SgOp.And or SgOp.Or or SgOp.Not
		|| (Op == SgOp.Select && Children[1].IsBoolean && Children[2].IsBoolean);

	/// <summary>
	/// Whether this is a constant equal to <paramref name="value"/>.
	/// </summary>
	public bool IsConstant(float value)
	{
		return Op == SgOp.Constant && Value == value;
	}

	/// <summary>
	/// For a sample, the address components; for other nodes, nothing.
	/// </summary>
	public ReadOnlySpan<SgExpression> Coordinates => Op == SgOp.Sample ? Children.AsSpan(0, Texture!.CoordinateCount) : [];

	/// <inheritdoc/>
	public override string ToString()
	{
		StringBuilder builder = new();
		Append(builder, 0);
		return builder.ToString();
	}

	private void Append(StringBuilder builder, int depth)
	{
		if (depth > 12)
		{
			builder.Append("...");
			return;
		}
		switch (Op)
		{
			case SgOp.Constant:
				builder.Append(Value.ToString("R", CultureInfo.InvariantCulture));
				return;
			case SgOp.IntegerConstant:
				builder.Append($"0x{Bits.ToString("X8", CultureInfo.InvariantCulture)}u");
				return;
			case SgOp.Source:
				builder.Append(Source.ToString());
				return;
			case SgOp.Unknown:
				builder.Append($"?({Reason})");
				return;
			case SgOp.Sample:
				builder.Append($"{Texture!.Name}[{"xyzw"[Channel]}](");
				break;
			case SgOp.Compare:
				builder.Append($"{Relation}(");
				break;
			default:
				builder.Append($"{Op}(");
				break;
		}
		for (int i = 0; i < Children.Length; i++)
		{
			if (i > 0)
			{
				builder.Append(", ");
			}
			Children[i].Append(builder, depth + 1);
		}
		builder.Append(')');
	}
}
