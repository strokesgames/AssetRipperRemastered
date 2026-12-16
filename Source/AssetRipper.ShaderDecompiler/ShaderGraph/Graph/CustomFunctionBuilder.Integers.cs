using AssetRipper.ShaderDecompiler.ShaderGraph.Expressions;
using System.Globalization;

namespace AssetRipper.ShaderDecompiler.ShaderGraph.Graph;

internal sealed partial class CustomFunctionBuilder
{
	/// <summary>
	/// The HLSL type of a written value.
	/// </summary>
	private enum HlslKind
	{
		/// <summary>A float vector.</summary>
		Float,
		/// <summary>A boolean vector.</summary>
		Bool,
		/// <summary>An unsigned integer vector, which also holds the integer patterns that signed operations read.</summary>
		UInt,
	}

	private readonly Dictionary<VectorExpression, HlslKind> kinds = [];


	/// <summary>
	/// The type <paramref name="value"/> is written with.
	/// </summary>
	/// <remarks>
	/// <para>
	/// Integer patterns are written as <c>uint</c>; the signed operations reinterpret them with <c>asint</c>, which keeps every bit,
	/// so the program computes what the compiled instructions computed.
	/// </para>
	/// <para>
	/// A selection or a vector that holds an integer pattern is written as <c>uint</c> too. Written as a float, the pattern would
	/// become <c>asfloat(&lt;literal&gt;)</c>, and compilers fold such a literal as a float: a denormal becomes 0 and -0 equals 0,
	/// so <c>c ? asfloat(1u) : 0.0</c> compiles to 0 although the compiled <c>movc</c> or <c>and</c> kept the bits.
	/// </para>
	/// </remarks>
	private HlslKind KindOf(VectorExpression value)
	{
		if (kinds.TryGetValue(value, out HlslKind known))
		{
			return known;
		}
		HlslKind kind;
		if (value.Kind == VectorKind.Combine)
		{
			kind = value.Children.All(c => KindOf(c) == HlslKind.UInt) || value.Children.Any(HasFloatUnsafeBits) ? HlslKind.UInt : HlslKind.Float;
		}
		else if (value.Kind == VectorKind.Source && value.Source.Kind == SgSourceKind.Semantic && value.Source.Name == SgSource.FrontFace)
		{
			// The Is Front Face port is a bool.
			kind = HlslKind.Bool;
		}
		else if (value.Kind != VectorKind.Operation)
		{
			kind = HlslKind.Float;
		}
		else if (value.Op is SgOp.Compare or SgOp.And or SgOp.Or or SgOp.Not)
		{
			kind = HlslKind.Bool;
		}
		else if (value.Op == SgOp.Select)
		{
			// The selection moves bits: when either branch is an integer pattern, the other branch is reinterpreted instead.
			kind = KindOf(value.Children[1]) == HlslKind.UInt || KindOf(value.Children[2]) == HlslKind.UInt ? HlslKind.UInt : HlslKind.Float;
		}
		else
		{
			kind = SgIntegerOps.IsIntegerOp(value.Op) ? HlslKind.UInt : HlslKind.Float;
		}
		kinds[value] = kind;
		return kind;
	}

	/// <summary>
	/// Whether <paramref name="value"/> is an integer constant whose bits a float literal does not keep: anything but 0 and a
	/// normal float, such as small integers (denormals), -0, NaN and infinity.
	/// </summary>
	private static bool HasFloatUnsafeBits(VectorExpression value)
	{
		if (value.Kind != VectorKind.Operation || value.Op != SgOp.IntegerConstant)
		{
			return false;
		}
		uint bits = value.IntegerBits;
		return bits != 0 && !float.IsNormal(BitConverter.UInt32BitsToSingle(bits));
	}

	/// <summary>
	/// <paramref name="value"/> as floats: an integer pattern is reinterpreted with <c>asfloat</c>.
	/// </summary>
	private string EmitFloat(VectorExpression value, bool vertex)
	{
		string text = Emit(value, vertex);
		return KindOf(value) == HlslKind.UInt ? $"asfloat({text})" : text;
	}

	/// <summary>
	/// <paramref name="value"/> as an integer pattern: floats are reinterpreted with <c>asuint</c> (constants are written as
	/// their bits) and booleans become the masks the compiled comparisons produce.
	/// </summary>
	private string EmitUInt(VectorExpression value, bool vertex)
	{
		switch (KindOf(value))
		{
			case HlslKind.UInt:
				return Emit(value, vertex);
			case HlslKind.Bool:
				return $"({Emit(value, vertex)} ? {Mask(value.Width, uint.MaxValue)} : {Mask(value.Width, 0)})";
			default:
				if (value.Kind == VectorKind.Constant)
				{
					uint[] bits = [.. value.Values.Select(BitConverter.SingleToUInt32Bits)];
					return bits.Length == 1 ? UIntLiteral(bits[0]) : $"{UIntType(bits.Length)}({string.Join(", ", bits.Select(UIntLiteral))})";
				}
				return $"asuint({Emit(value, vertex)})";
		}
	}

	private string EmitCombine(VectorExpression value, bool vertex)
	{
		string width = value.Width.ToString(CultureInfo.InvariantCulture);
		return KindOf(value) == HlslKind.UInt
			? $"uint{width}({string.Join(", ", value.Children.Select(c => EmitUInt(c, vertex)))})"
			: $"float{width}({string.Join(", ", value.Children.Select(c => EmitFloat(c, vertex)))})";
	}

	/// <summary>
	/// Writes an integer operation or a conversion between integers and floats with the HLSL operators that compile to the same
	/// instruction.
	/// </summary>
	private string EmitInteger(VectorExpression value, bool vertex)
	{
		VectorExpression[] c = value.Children;
		string U(int i)
		{
			return EmitUInt(c[i], vertex);
		}
		string F(int i)
		{
			return EmitFloat(c[i], vertex);
		}
		string width = value.Width == 1 ? string.Empty : value.Width.ToString(CultureInfo.InvariantCulture);
		return value.Op switch
		{
			SgOp.IntegerConstant => UIntLiteral(value.IntegerBits),
			SgOp.IntegerAdd => $"({U(0)} + {U(1)})",
			SgOp.IntegerMultiply => $"({U(0)} * {U(1)})",
			SgOp.UnsignedDivide => $"({U(0)} / {U(1)})",
			SgOp.UnsignedRemainder => $"({U(0)} % {U(1)})",
			SgOp.IntegerMinimum => $"asuint(min(asint({U(0)}), asint({U(1)})))",
			SgOp.IntegerMaximum => $"asuint(max(asint({U(0)}), asint({U(1)})))",
			SgOp.UnsignedMinimum => $"min({U(0)}, {U(1)})",
			SgOp.UnsignedMaximum => $"max({U(0)}, {U(1)})",
			SgOp.ShiftLeft => $"({U(0)} << {U(1)})",
			SgOp.ShiftRightArithmetic => $"asuint(asint({U(0)}) >> {U(1)})",
			SgOp.ShiftRightLogical => $"({U(0)} >> {U(1)})",
			SgOp.BitAnd => $"({U(0)} & {U(1)})",
			SgOp.BitOr => $"({U(0)} | {U(1)})",
			SgOp.BitXor => $"({U(0)} ^ {U(1)})",
			SgOp.BitNot => $"(~{U(0)})",
			SgOp.FloatToInt => $"asuint(int{width}({F(0)}))",
			SgOp.FloatToUInt => $"uint{width}({F(0)})",
			SgOp.IntToFloat => $"float{width}(asint({U(0)}))",
			SgOp.UIntToFloat => $"float{width}({U(0)})",
			SgOp.HalfToFloat => $"f16tof32({U(0)})",
			SgOp.FloatToHalf => $"f32tof16({F(0)})",
			SgOp.CountBits => $"countbits({U(0)})",
			SgOp.BitReverse => $"reversebits({U(0)})",
			// The low five bits of the width and offset count, like the shifts the formulas use; a width of 0 gives 0.
			SgOp.BitFieldExtractUnsigned => $"(({U(2)} >> {U(1)}) & ((1u << {U(0)}) - 1u))",
			SgOp.BitFieldExtractSigned => EmitSignedExtract(U(0), U(1), U(2)),
			SgOp.BitFieldInsert => $"((({U(2)} << {U(1)}) & (((1u << {U(0)}) - 1u) << {U(1)})) | ({U(3)} & ~(((1u << {U(0)}) - 1u) << {U(1)})))",
			_ => throw new InvalidOperationException($"{value.Op} has no HLSL form."),
		};
	}

	/// <summary>
	/// DXBC <c>ibfe</c>: 0 for a width of 0; otherwise the field shifted to the top and back with an arithmetic shift, or, when the
	/// field reaches the top bit, the value shifted right arithmetically by the offset.
	/// </summary>
	private static string EmitSignedExtract(string width, string offset, string value)
	{
		string w = $"({width} & 31u)";
		string o = $"({offset} & 31u)";
		return $"(({w} == 0u) ? 0u : ((({w} + {o}) < 32u) ? asuint(asint({value} << (32u - ({w} + {o}))) >> (32u - {w})) : asuint(asint({value}) >> {o})))";
	}

	private string EmitIntegerComparison(VectorExpression value, bool vertex)
	{
		if (NodeConverter.IsFrontFaceTest(value))
		{
			return Emit(value.Children[0], vertex);
		}
		string relation = value.Relation switch
		{
			SgCompare.Equal => "==",
			SgCompare.NotEqual => "!=",
			SgCompare.Less => "<",
			SgCompare.LessEqual => "<=",
			SgCompare.Greater => ">",
			_ => ">=",
		};
		string left = EmitUInt(value.Children[0], vertex);
		string right = EmitUInt(value.Children[1], vertex);
		bool signed = !value.IsUnsignedComparison && value.Relation is not (SgCompare.Equal or SgCompare.NotEqual);
		return signed ? $"(asint({left}) {relation} asint({right}))" : $"({left} {relation} {right})";
	}

	private static string Mask(int width, uint bits)
	{
		string literal = UIntLiteral(bits);
		return width == 1 ? literal : $"{UIntType(width)}({string.Join(", ", Enumerable.Repeat(literal, width))})";
	}

	private static string UIntType(int width)
	{
		return width == 1 ? "uint" : $"uint{width.ToString(CultureInfo.InvariantCulture)}";
	}

	/// <summary>
	/// An unsigned literal: decimal for small values, hexadecimal for masks and other large ones.
	/// </summary>
	private static string UIntLiteral(uint bits)
	{
		return bits < 65536 ? $"{bits.ToString(CultureInfo.InvariantCulture)}u" : $"0x{bits.ToString("X8", CultureInfo.InvariantCulture)}u";
	}
}
