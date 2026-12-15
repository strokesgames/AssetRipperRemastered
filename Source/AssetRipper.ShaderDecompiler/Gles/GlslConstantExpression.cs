using System.Globalization;

namespace AssetRipper.ShaderDecompiler.Gles;

/// <summary>
/// Evaluates the integer expressions of #if directives.
/// </summary>
/// <remarks>
/// Identifiers left after macro expansion count as 0. Division by zero gives 0 instead of failing, since such branches are
/// normally inactive anyway. Nesting deeper than <see cref="GlslParser.MaxDepth"/> is an error, as in the parser.
/// </remarks>
internal static class GlslConstantExpression
{
	private static readonly string[][] BinaryLevels =
	[
		["||"],
		["&&"],
		["|"],
		["^"],
		["&"],
		["==", "!="],
		["<", ">", "<=", ">="],
		["<<", ">>"],
		["+", "-"],
		["*", "/", "%"],
	];

	/// <summary>
	/// Evaluates the expression that starts at <paramref name="position"/> and advances past it.
	/// </summary>
	/// <param name="tokens">Preprocessing tokens without whitespace.</param>
	/// <param name="position">The first token; on return, the first token after the expression.</param>
	public static long Evaluate(IReadOnlyList<string> tokens, ref int position)
	{
		return Evaluate(tokens, ref position, 0);
	}

	private static long Evaluate(IReadOnlyList<string> tokens, ref int position, int depth)
	{
		if (depth > GlslParser.MaxDepth)
		{
			throw new GlslTranslationException($"An #if expression nests more than {GlslParser.MaxDepth} levels deep.");
		}
		long condition = EvaluateBinary(tokens, ref position, 0, depth);
		if (position < tokens.Count && tokens[position] == "?")
		{
			position++;
			long whenTrue = Evaluate(tokens, ref position, depth + 1);
			Expect(tokens, ref position, ":");
			long whenFalse = Evaluate(tokens, ref position, depth + 1);
			return condition != 0 ? whenTrue : whenFalse;
		}
		return condition;
	}

	private static long EvaluateBinary(IReadOnlyList<string> tokens, ref int position, int level, int depth)
	{
		if (level == BinaryLevels.Length)
		{
			return EvaluateUnary(tokens, ref position, depth);
		}
		long left = EvaluateBinary(tokens, ref position, level + 1, depth);
		while (position < tokens.Count && BinaryLevels[level].Contains(tokens[position], StringComparer.Ordinal))
		{
			string op = tokens[position];
			position++;
			long right = EvaluateBinary(tokens, ref position, level + 1, depth);
			left = unchecked(op switch
			{
				"||" => (left != 0 || right != 0) ? 1 : 0,
				"&&" => (left != 0 && right != 0) ? 1 : 0,
				"|" => left | right,
				"^" => left ^ right,
				"&" => left & right,
				"==" => left == right ? 1 : 0,
				"!=" => left != right ? 1 : 0,
				"<" => left < right ? 1 : 0,
				">" => left > right ? 1 : 0,
				"<=" => left <= right ? 1 : 0,
				">=" => left >= right ? 1 : 0,
				"<<" => left << (int)(right & 63),
				">>" => left >> (int)(right & 63),
				"+" => left + right,
				"-" => left - right,
				"*" => left * right,
				"/" => right == 0 ? 0 : left / right,
				_ => right == 0 ? 0 : left % right,
			});
		}
		return left;
	}

	private static long EvaluateUnary(IReadOnlyList<string> tokens, ref int position, int depth)
	{
		if (position >= tokens.Count)
		{
			throw new GlslTranslationException("Unexpected end of #if expression.");
		}
		if (depth > GlslParser.MaxDepth)
		{
			throw new GlslTranslationException($"An #if expression nests more than {GlslParser.MaxDepth} levels deep.");
		}
		string token = tokens[position];
		position++;
		switch (token)
		{
			case "!":
				return EvaluateUnary(tokens, ref position, depth + 1) == 0 ? 1 : 0;
			case "~":
				return ~EvaluateUnary(tokens, ref position, depth + 1);
			case "-":
				return unchecked(-EvaluateUnary(tokens, ref position, depth + 1));
			case "+":
				return EvaluateUnary(tokens, ref position, depth + 1);
			case "(":
				{
					long value = Evaluate(tokens, ref position, depth + 1);
					Expect(tokens, ref position, ")");
					return value;
				}
		}
		if (GlslPreprocessor.IsIdentifier(token))
		{
			return 0;
		}
		if (TryParseInteger(token, out long number))
		{
			return number;
		}
		throw new GlslTranslationException($"Unexpected '{token}' in #if expression.");
	}

	private static void Expect(IReadOnlyList<string> tokens, ref int position, string expected)
	{
		if (position >= tokens.Count || tokens[position] != expected)
		{
			throw new GlslTranslationException($"Expected '{expected}' in #if expression.");
		}
		position++;
	}

	/// <summary>
	/// Parses a decimal, octal or hexadecimal integer literal with an optional u suffix.
	/// </summary>
	public static bool TryParseInteger(string text, out long value)
	{
		string digits = text.TrimEnd('u', 'U');
		if (digits.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
		{
			return long.TryParse(digits.AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out value);
		}
		if (digits.Length > 1 && digits[0] == '0' && digits.All(char.IsAsciiDigit))
		{
			value = 0;
			foreach (char c in digits)
			{
				if (c > '7')
				{
					return false;
				}
				value = unchecked(value * 8 + (c - '0'));
			}
			return true;
		}
		return long.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out value);
	}
}
