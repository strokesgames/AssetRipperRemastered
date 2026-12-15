namespace AssetRipper.ShaderDecompiler.Gles;

/// <summary>
/// Operator precedence levels of HLSL (the same as C), used to parenthesize translated expressions only where needed.
/// </summary>
internal static class HlslPrecedence
{
	/// <summary>
	/// The comma operator.
	/// </summary>
	public const int Sequence = 1;

	/// <summary>
	/// Assignments.
	/// </summary>
	public const int Assignment = 2;

	/// <summary>
	/// The ?: operator.
	/// </summary>
	public const int Conditional = 3;

	/// <summary>
	/// ||.
	/// </summary>
	public const int LogicalOr = 4;

	/// <summary>
	/// &amp;&amp;.
	/// </summary>
	public const int LogicalAnd = 5;

	/// <summary>
	/// |.
	/// </summary>
	public const int BitwiseOr = 6;

	/// <summary>
	/// ^.
	/// </summary>
	public const int BitwiseXor = 7;

	/// <summary>
	/// &amp;.
	/// </summary>
	public const int BitwiseAnd = 8;

	/// <summary>
	/// == and !=.
	/// </summary>
	public const int Equality = 9;

	/// <summary>
	/// &lt;, &gt;, &lt;= and &gt;=.
	/// </summary>
	public const int Relational = 10;

	/// <summary>
	/// &lt;&lt; and &gt;&gt;.
	/// </summary>
	public const int Shift = 11;

	/// <summary>
	/// + and -.
	/// </summary>
	public const int Additive = 12;

	/// <summary>
	/// *, / and %.
	/// </summary>
	public const int Multiplicative = 13;

	/// <summary>
	/// Prefix operators and casts.
	/// </summary>
	public const int Unary = 14;

	/// <summary>
	/// Member access, subscripts and postfix increments.
	/// </summary>
	public const int Postfix = 15;

	/// <summary>
	/// Identifiers, literals, calls and parenthesized expressions.
	/// </summary>
	public const int Primary = 16;

	/// <summary>
	/// The precedence of a binary operator.
	/// </summary>
	public static int Of(string op)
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
