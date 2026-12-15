namespace AssetRipper.ShaderDecompiler.Gles;

/// <summary>
/// Splits preprocessed GLSL into tokens.
/// </summary>
internal static class GlslLexer
{
	private static readonly string[] Punctuators =
	[
		"<<=", ">>=",
		"++", "--", "<<", ">>", "<=", ">=", "==", "!=", "&&", "||", "^^", "+=", "-=", "*=", "/=", "%=", "&=", "|=", "^=",
	];

	/// <summary>
	/// Tokenizes <paramref name="source"/>, which must not contain comments or directives. The list ends with an <see cref="GlslTokenKind.End"/> token.
	/// </summary>
	/// <exception cref="GlslTranslationException">The source contains a character GLSL does not use.</exception>
	public static List<GlslToken> Tokenize(string source)
	{
		List<GlslToken> tokens = [];
		int line = 1;
		int i = 0;
		while (i < source.Length)
		{
			char c = source[i];
			if (c == '\n')
			{
				line++;
				i++;
				continue;
			}
			if (char.IsWhiteSpace(c))
			{
				i++;
				continue;
			}
			int start = i;
			if (char.IsAsciiLetter(c) || c == '_')
			{
				while (i < source.Length && (char.IsAsciiLetterOrDigit(source[i]) || source[i] == '_'))
				{
					i++;
				}
				tokens.Add(new GlslToken(GlslTokenKind.Identifier, source[start..i], line));
				continue;
			}
			if (char.IsAsciiDigit(c) || (c == '.' && i + 1 < source.Length && char.IsAsciiDigit(source[i + 1])))
			{
				tokens.Add(ReadNumber(source, ref i, line));
				continue;
			}
			string? punctuator = Punctuators.FirstOrDefault(p => string.CompareOrdinal(source, i, p, 0, p.Length) == 0);
			if (punctuator is not null)
			{
				i += punctuator.Length;
				tokens.Add(new GlslToken(GlslTokenKind.Punctuator, punctuator, line));
				continue;
			}
			if ("+-*/%<>=!~&|^?:;,.()[]{}".Contains(c, StringComparison.Ordinal))
			{
				i++;
				tokens.Add(new GlslToken(GlslTokenKind.Punctuator, c.ToString(), line));
				continue;
			}
			throw new GlslTranslationException($"Unexpected character '{c}' on line {line}.");
		}
		tokens.Add(new GlslToken(GlslTokenKind.End, string.Empty, line));
		return tokens;
	}

	private static GlslToken ReadNumber(string source, ref int i, int line)
	{
		int start = i;
		if (source[i] == '0' && i + 1 < source.Length && (source[i + 1] == 'x' || source[i + 1] == 'X'))
		{
			i += 2;
			while (i < source.Length && char.IsAsciiHexDigit(source[i]))
			{
				i++;
			}
			if (i < source.Length && (source[i] == 'u' || source[i] == 'U'))
			{
				i++;
			}
			return new GlslToken(GlslTokenKind.IntLiteral, source[start..i], line);
		}

		bool isFloat = false;
		while (i < source.Length && char.IsAsciiDigit(source[i]))
		{
			i++;
		}
		if (i < source.Length && source[i] == '.')
		{
			isFloat = true;
			i++;
			while (i < source.Length && char.IsAsciiDigit(source[i]))
			{
				i++;
			}
		}
		if (i < source.Length && (source[i] == 'e' || source[i] == 'E'))
		{
			int exponent = i + 1;
			if (exponent < source.Length && (source[exponent] == '+' || source[exponent] == '-'))
			{
				exponent++;
			}
			if (exponent < source.Length && char.IsAsciiDigit(source[exponent]))
			{
				isFloat = true;
				i = exponent;
				while (i < source.Length && char.IsAsciiDigit(source[i]))
				{
					i++;
				}
			}
		}
		if (i < source.Length && (source[i] == 'f' || source[i] == 'F'))
		{
			isFloat = true;
			i++;
		}
		else if (i + 1 < source.Length && (source[i] == 'l' || source[i] == 'L') && (source[i + 1] == 'f' || source[i + 1] == 'F'))
		{
			isFloat = true;
			i += 2;
		}
		else if (!isFloat && i < source.Length && (source[i] == 'u' || source[i] == 'U'))
		{
			i++;
		}
		return new GlslToken(isFloat ? GlslTokenKind.FloatLiteral : GlslTokenKind.IntLiteral, source[start..i], line);
	}
}
