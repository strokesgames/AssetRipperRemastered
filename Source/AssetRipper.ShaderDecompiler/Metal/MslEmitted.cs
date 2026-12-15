using System.Text;

namespace AssetRipper.ShaderDecompiler.Metal;

/// <summary>
/// Operator precedence levels of translated HLSL expressions, used to add only the parentheses that are needed.
/// </summary>
internal static class MslPrecedence
{
	public const int Comma = 0;
	public const int Assignment = 1;
	public const int Conditional = 2;
	public const int LogicalOr = 3;
	public const int LogicalAnd = 4;
	public const int BitwiseOr = 5;
	public const int BitwiseXor = 6;
	public const int BitwiseAnd = 7;
	public const int Equality = 8;
	public const int Relational = 9;
	public const int Shift = 10;
	public const int Additive = 11;
	public const int Multiplicative = 12;
	public const int Unary = 13;
	public const int Postfix = 14;
	public const int Primary = 15;

	/// <summary>
	/// The precedence of a binary operator.
	/// </summary>
	public static int OfBinary(string op)
	{
		return op switch
		{
			"||" => LogicalOr,
			"&&" => LogicalAnd,
			"|" => BitwiseOr,
			"^" => BitwiseXor,
			"&" => BitwiseAnd,
			"==" or "!=" => Equality,
			"<" or ">" or "<=" or ">=" => Relational,
			"<<" or ">>" => Shift,
			"+" or "-" => Additive,
			_ => Multiplicative,
		};
	}
}

/// <summary>
/// What a translated expression stands for. Most are values; the others only make sense as the target of a member access,
/// index or method call, which turns them into HLSL.
/// </summary>
internal enum MslValueKind
{
	/// <summary>
	/// An HLSL value.
	/// </summary>
	Value,
	/// <summary>
	/// A constant buffer parameter; its members are HLSL globals.
	/// </summary>
	ConstantBuffer,
	/// <summary>
	/// A constant buffer that holds an array of structs, indexed by element.
	/// </summary>
	StructArrayBuffer,
	/// <summary>
	/// A matrix that HLSLcc split into column vectors, <c>hlslcc_mtx4x4Name[i]</c>.
	/// </summary>
	SplitMatrix,
	/// <summary>
	/// One column of a matrix.
	/// </summary>
	MatrixColumn,
	/// <summary>
	/// A matrix built from columns, written as <c>transpose(T(columns))</c>.
	/// </summary>
	TransposedMatrix,
	/// <summary>
	/// A texture.
	/// </summary>
	Texture,
	/// <summary>
	/// A method of a texture, before its call.
	/// </summary>
	Method,
	/// <summary>
	/// A device buffer SPIRV-Cross passes as a reference to a struct whose one member is the runtime array of elements
	/// (<c>_Buffer._m0[i]</c>); <see cref="MslEmitted.Method"/> holds that member's name.
	/// </summary>
	RuntimeArrayBuffer,
	/// <summary>
	/// A raw (byte address) buffer, indexed by 32-bit word.
	/// </summary>
	RawBuffer,
	/// <summary>
	/// One 32-bit word of a raw buffer: <see cref="MslEmitted.MatrixText"/> is the buffer, <see cref="MslEmitted.ColumnText"/> the byte address.
	/// It is read with <c>Load</c> and written with <c>Store</c>.
	/// </summary>
	RawBufferElement,
	/// <summary>
	/// A member of a stage input struct that is read through interpolation functions; its value is the member itself.
	/// </summary>
	Interpolant,
}

/// <summary>
/// A translated expression: its HLSL text, type and precedence, plus what it stands for when it is not a plain value.
/// </summary>
/// <param name="Text">The HLSL text.</param>
/// <param name="Type">The MSL type of the value.</param>
/// <param name="Precedence">The precedence of the outermost operator of <paramref name="Text"/>.</param>
/// <param name="Kind">What the expression stands for.</param>
/// <param name="MatrixText">For a split matrix, the HLSL matrix name; for a column, the matrix expression; for a transposed matrix, the inner constructor.</param>
/// <param name="MatrixCount">For a split matrix, the number of matrices in the array, or 0 when it is one matrix.</param>
/// <param name="Column">For a matrix column, the constant column index, or -1 when it is dynamic.</param>
/// <param name="ColumnText">For a dynamic matrix column, the index expression.</param>
/// <param name="Method">For a texture method, the method name.</param>
internal sealed record class MslEmitted(string Text, MslType Type, int Precedence, MslValueKind Kind, string MatrixText, int MatrixCount, int Column, string ColumnText, string Method)
{
	/// <summary>
	/// Creates a plain value.
	/// </summary>
	public static MslEmitted Value(string text, MslType type, int precedence)
	{
		return new(text, type, precedence, MslValueKind.Value, string.Empty, 0, -1, string.Empty, string.Empty);
	}

	/// <summary>
	/// Creates a special expression.
	/// </summary>
	public static MslEmitted Special(MslValueKind kind, string text, MslType type)
	{
		return new(text, type, MslPrecedence.Primary, kind, string.Empty, 0, -1, string.Empty, string.Empty);
	}

	/// <summary>
	/// The text, parenthesized when its precedence is lower than <paramref name="minimum"/>.
	/// </summary>
	public string Wrap(int minimum)
	{
		string text = AsValue().Text;
		int precedence = AsValue().Precedence;
		return precedence < minimum ? $"({text})" : text;
	}

	/// <summary>
	/// The expression as an HLSL value; matrix columns become swizzles or a transposed index.
	/// </summary>
	public MslEmitted AsValue()
	{
		return Kind switch
		{
			MslValueKind.MatrixColumn when Column >= 0 => Value($"{MatrixText}.{GetColumnSwizzle(Column, Type.Columns)}", Type, MslPrecedence.Postfix),
			MslValueKind.MatrixColumn => Value($"transpose({MatrixText})[{ColumnText}]", Type, MslPrecedence.Postfix),
			MslValueKind.RawBufferElement => Type.Scalar switch
			{
				MslScalarType.Float => Value($"asfloat({MatrixText}.Load({ColumnText}))", Type, MslPrecedence.Primary),
				MslScalarType.Int => Value($"asint({MatrixText}.Load({ColumnText}))", Type, MslPrecedence.Primary),
				_ => Value($"{MatrixText}.Load({ColumnText})", Type, MslPrecedence.Postfix),
			},
			MslValueKind.Interpolant => Value(Text, Type, Precedence),
			_ => this,
		};
	}

	/// <summary>
	/// The matrix element swizzle that reads components of column <paramref name="column"/>, such as <c>_m01_m11_m21</c>.
	/// </summary>
	/// <param name="column">The column index.</param>
	/// <param name="rows">The number of rows to read.</param>
	public static string GetColumnSwizzle(int column, int rows)
	{
		List<int> components = [];
		for (int row = 0; row < rows; row++)
		{
			components.Add(row);
		}
		return GetColumnSwizzle(column, components);
	}

	/// <summary>
	/// The matrix element swizzle that reads the given rows of column <paramref name="column"/>.
	/// </summary>
	public static string GetColumnSwizzle(int column, IReadOnlyList<int> rows)
	{
		StringBuilder builder = new();
		foreach (int row in rows)
		{
			builder.Append("_m").Append((char)('0' + row)).Append((char)('0' + column));
		}
		return builder.ToString();
	}
}
