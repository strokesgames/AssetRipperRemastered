using System.Globalization;
using System.Text;

namespace AssetRipper.ShaderDecompiler.Metal.Syntax;

/// <summary>
/// Turns MSL source into tokens, applying the preprocessor directives Unity's Metal programs use.
/// </summary>
/// <remarks>
/// <para>
/// Comments are removed, <c>#include</c> and <c>#pragma</c> lines are dropped, conditional blocks are evaluated and
/// <c>#define</c> macros, object-like and function-like with <c>##</c> pasting, are expanded.
/// </para>
/// <para>
/// HLSLcc only uses the preprocessor for the framebuffer fetch attribute and the level of detail query, which it guards with
/// <c>__METAL_VERSION__</c>.
/// The version is taken as <see cref="MetalVersion"/>, the Metal 2.3 that Unity 2021 and later require on macOS.
/// </para>
/// </remarks>
internal static class MslLexer
{
	/// <summary>
	/// The value of <c>__METAL_VERSION__</c> in conditional directives.
	/// </summary>
	public const int MetalVersion = 230;

	private const int MaxExpansionDepth = 32;

	private static readonly string[] Punctuators =
	[
		"<<=", ">>=", "...",
		"##", "::", "->", "++", "--", "<<", ">>", "<=", ">=", "==", "!=", "&&", "||", "+=", "-=", "*=", "/=", "%=", "&=", "|=", "^=",
		"+", "-", "*", "/", "%", "&", "|", "^", "~", "!", "=", "<", ">", "?", ":", ";", ",", ".", "(", ")", "{", "}", "[", "]", "#",
	];

	/// <summary>
	/// A macro defined with <c>#define</c>.
	/// </summary>
	/// <param name="Parameters">The parameter names, or null for an object-like macro.</param>
	/// <param name="Body">The replacement tokens.</param>
	private sealed record class Macro(IReadOnlyList<string>? Parameters, IReadOnlyList<MslToken> Body);

	/// <summary>
	/// Tokenizes <paramref name="source"/>. The result ends with an <see cref="MslTokenKind.End"/> token.
	/// </summary>
	/// <exception cref="MslSyntaxException">The source contains a character or directive that cannot be read.</exception>
	public static List<MslToken> Tokenize(string source)
	{
		string code = RemoveComments(source);
		Dictionary<string, Macro> macros = new(StringComparer.Ordinal);
		List<MslToken> tokens = [];
		Stack<(bool Active, bool Taken, bool ParentActive)> conditions = new();
		bool active = true;

		string[] lines = code.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
		for (int i = 0; i < lines.Length; i++)
		{
			int lineNumber = i + 1;
			string line = lines[i];
			while (line.EndsWith('\\') && i + 1 < lines.Length)
			{
				i++;
				line = line[..^1] + " " + lines[i];
			}

			string trimmed = line.TrimStart();
			if (trimmed.StartsWith('#'))
			{
				string directive = trimmed[1..].Trim();
				if (active && directive == "else" && conditions.Count > 0 && tokens.Count > 0 && tokens[^1].IsIdentifier("else"))
				{
					// HLSLcc guards its level of detail query as "#if __METAL_VERSION__ >= 230 / if (has_lod_query) query; else /
					// #else / fallback; / #endif", which would make the else take the statement after the #endif. The fallback
					// is the else branch it means, so the #else block is kept.
					continue;
				}
				active = ProcessDirective(directive, lineNumber, macros, conditions, active);
				continue;
			}
			if (active)
			{
				LexLine(line, lineNumber, tokens);
			}
		}
		if (conditions.Count > 0)
		{
			throw new MslSyntaxException("An #if block is not closed.");
		}

		List<MslToken> expanded = macros.Count == 0 ? tokens : Expand(tokens, macros, 0, new HashSet<string>(StringComparer.Ordinal));
		expanded.Add(new MslToken(MslTokenKind.End, string.Empty, lines.Length));
		return expanded;
	}

	private static bool ProcessDirective(string directive, int line, Dictionary<string, Macro> macros, Stack<(bool Active, bool Taken, bool ParentActive)> conditions, bool active)
	{
		int nameEnd = 0;
		while (nameEnd < directive.Length && (char.IsLetter(directive[nameEnd]) || directive[nameEnd] == '_'))
		{
			nameEnd++;
		}
		string name = directive[..nameEnd];
		string rest = directive[nameEnd..].Trim();
		switch (name)
		{
			case "if":
			case "ifdef":
			case "ifndef":
				{
					bool value = name switch
					{
						"ifdef" => macros.ContainsKey(rest) || IsPredefined(rest),
						"ifndef" => !(macros.ContainsKey(rest) || IsPredefined(rest)),
						_ => active && EvaluateCondition(rest, line, macros),
					};
					conditions.Push((active && value, active && value, active));
					return active && value;
				}
			case "elif":
				{
					(bool _, bool taken, bool parentActive) = PopCondition(conditions, line);
					bool value = parentActive && !taken && EvaluateCondition(rest, line, macros);
					conditions.Push((value, taken || value, parentActive));
					return value;
				}
			case "else":
				{
					(bool _, bool taken, bool parentActive) = PopCondition(conditions, line);
					bool value = parentActive && !taken;
					conditions.Push((value, true, parentActive));
					return value;
				}
			case "endif":
				{
					(bool _, bool _, bool parentActive) = PopCondition(conditions, line);
					return parentActive;
				}
			case "define":
				if (active)
				{
					Define(rest, line, macros);
				}
				return active;
			case "undef":
				if (active)
				{
					macros.Remove(rest);
				}
				return active;
			case "include":
			case "pragma":
			case "line":
			case "":
				return active;
			case "error":
				if (active)
				{
					throw new MslSyntaxException($"#error on line {line}: {rest}");
				}
				return active;
			default:
				throw new MslSyntaxException($"Unknown preprocessor directive #{name} on line {line}.");
		}
	}

	private static (bool Active, bool Taken, bool ParentActive) PopCondition(Stack<(bool Active, bool Taken, bool ParentActive)> conditions, int line)
	{
		if (conditions.Count == 0)
		{
			throw new MslSyntaxException($"Conditional directive without #if on line {line}.");
		}
		return conditions.Pop();
	}

	private static bool IsPredefined(string name)
	{
		return name is "__METAL_VERSION__" or "__METAL_MACOS__" or "__HAVE_MAD24__";
	}

	private static void Define(string text, int line, Dictionary<string, Macro> macros)
	{
		int nameEnd = 0;
		while (nameEnd < text.Length && (char.IsLetterOrDigit(text[nameEnd]) || text[nameEnd] == '_'))
		{
			nameEnd++;
		}
		if (nameEnd == 0)
		{
			throw new MslSyntaxException($"#define without a name on line {line}.");
		}
		string name = text[..nameEnd];
		List<string>? parameters = null;
		string body = text[nameEnd..];
		if (body.StartsWith('('))
		{
			int close = body.IndexOf(')');
			if (close < 0)
			{
				throw new MslSyntaxException($"Unclosed macro parameter list on line {line}.");
			}
			parameters = body[1..close].Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToList();
			body = body[(close + 1)..];
		}
		List<MslToken> bodyTokens = [];
		LexLine(body, line, bodyTokens);
		macros[name] = new Macro(parameters, bodyTokens);
	}

	private static bool EvaluateCondition(string expression, int line, Dictionary<string, Macro> macros)
	{
		List<MslToken> tokens = [];
		LexLine(expression, line, tokens);
		int position = 0;
		long value = new ConditionEvaluator(tokens, macros).Evaluate(ref position);
		return value != 0;
	}

	/// <summary>
	/// Evaluates the integer expression of an <c>#if</c> or <c>#elif</c> directive.
	/// </summary>
	private sealed class ConditionEvaluator(List<MslToken> tokens, Dictionary<string, Macro> macros)
	{
		public long Evaluate(ref int position)
		{
			return Binary(ref position, 0);
		}

		private static int Precedence(string op)
		{
			return op switch
			{
				"||" => 1,
				"&&" => 2,
				"==" or "!=" => 3,
				"<" or ">" or "<=" or ">=" => 4,
				"+" or "-" => 5,
				"*" or "/" or "%" => 6,
				_ => -1,
			};
		}

		private long Binary(ref int position, int minPrecedence)
		{
			long left = Unary(ref position);
			while (position < tokens.Count && tokens[position].Kind == MslTokenKind.Punctuator)
			{
				string op = tokens[position].Text;
				int precedence = Precedence(op);
				if (precedence < 0 || precedence < minPrecedence)
				{
					break;
				}
				position++;
				long right = Binary(ref position, precedence + 1);
				left = op switch
				{
					"||" => (left != 0 || right != 0) ? 1 : 0,
					"&&" => (left != 0 && right != 0) ? 1 : 0,
					"==" => left == right ? 1 : 0,
					"!=" => left != right ? 1 : 0,
					"<" => left < right ? 1 : 0,
					">" => left > right ? 1 : 0,
					"<=" => left <= right ? 1 : 0,
					">=" => left >= right ? 1 : 0,
					"+" => unchecked(left + right),
					"-" => unchecked(left - right),
					"*" => unchecked(left * right),
					"/" => right == 0 ? 0 : left / right,
					_ => right == 0 ? 0 : left % right,
				};
			}
			return left;
		}

		private long Unary(ref int position)
		{
			if (position >= tokens.Count)
			{
				throw new MslSyntaxException("Incomplete #if expression.");
			}
			MslToken token = tokens[position++];
			if (token.IsPunctuator("!"))
			{
				return Unary(ref position) == 0 ? 1 : 0;
			}
			if (token.IsPunctuator("-"))
			{
				return unchecked(-Unary(ref position));
			}
			if (token.IsPunctuator("("))
			{
				long value = Evaluate(ref position);
				if (position < tokens.Count && tokens[position].IsPunctuator(")"))
				{
					position++;
				}
				return value;
			}
			if (token.Kind == MslTokenKind.Number)
			{
				string digits = token.Text.TrimEnd('u', 'U', 'l', 'L');
				return digits.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
					? long.Parse(digits[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture)
					: long.TryParse(digits, NumberStyles.Integer, CultureInfo.InvariantCulture, out long number) ? number : 0;
			}
			if (token.IsIdentifier("defined"))
			{
				bool parenthesized = position < tokens.Count && tokens[position].IsPunctuator("(");
				if (parenthesized)
				{
					position++;
				}
				string name = position < tokens.Count ? tokens[position++].Text : string.Empty;
				if (parenthesized && position < tokens.Count && tokens[position].IsPunctuator(")"))
				{
					position++;
				}
				return macros.ContainsKey(name) || IsPredefined(name) ? 1 : 0;
			}
			if (token.IsIdentifier("__METAL_VERSION__"))
			{
				return MetalVersion;
			}
			if (token.Kind == MslTokenKind.Identifier && macros.TryGetValue(token.Text, out Macro? macro) && macro.Parameters is null && macro.Body.Count == 1 && macro.Body[0].Kind == MslTokenKind.Number)
			{
				int bodyPosition = 0;
				return new ConditionEvaluator([.. macro.Body], macros).Unary(ref bodyPosition);
			}
			// Unknown identifiers are 0, as in C.
			return 0;
		}
	}

	private static List<MslToken> Expand(List<MslToken> tokens, Dictionary<string, Macro> macros, int depth, HashSet<string> expanding)
	{
		if (depth > MaxExpansionDepth)
		{
			throw new MslSyntaxException("Macro expansion is nested too deeply.");
		}
		List<MslToken> result = new(tokens.Count);
		for (int i = 0; i < tokens.Count; i++)
		{
			MslToken token = tokens[i];
			if (token.Kind != MslTokenKind.Identifier || expanding.Contains(token.Text) || !macros.TryGetValue(token.Text, out Macro? macro))
			{
				result.Add(token);
				continue;
			}

			List<MslToken> replacement;
			if (macro.Parameters is null)
			{
				replacement = Paste([.. macro.Body], token.Line);
			}
			else
			{
				if (i + 1 >= tokens.Count || !tokens[i + 1].IsPunctuator("("))
				{
					result.Add(token);
					continue;
				}
				List<List<MslToken>> arguments = ReadArguments(tokens, ref i);
				replacement = [];
				foreach (MslToken bodyToken in macro.Body)
				{
					int parameter = bodyToken.Kind == MslTokenKind.Identifier ? IndexOf(macro.Parameters, bodyToken.Text) : -1;
					if (parameter >= 0 && parameter < arguments.Count)
					{
						replacement.AddRange(arguments[parameter]);
					}
					else
					{
						replacement.Add(bodyToken with { Line = token.Line });
					}
				}
				replacement = Paste(replacement, token.Line);
			}

			expanding.Add(token.Text);
			result.AddRange(Expand(replacement, macros, depth + 1, expanding));
			expanding.Remove(token.Text);
		}
		return result;
	}

	private static int IndexOf(IReadOnlyList<string> list, string value)
	{
		for (int i = 0; i < list.Count; i++)
		{
			if (string.Equals(list[i], value, StringComparison.Ordinal))
			{
				return i;
			}
		}
		return -1;
	}

	private static List<List<MslToken>> ReadArguments(List<MslToken> tokens, ref int index)
	{
		// index points at the macro name; the next token is the opening parenthesis.
		index += 2;
		List<List<MslToken>> arguments = [[]];
		int depth = 0;
		for (; index < tokens.Count; index++)
		{
			MslToken token = tokens[index];
			if (token.IsPunctuator("(") || token.IsPunctuator("[") || token.IsPunctuator("{"))
			{
				depth++;
			}
			else if (token.IsPunctuator(")") || token.IsPunctuator("]") || token.IsPunctuator("}"))
			{
				if (depth == 0)
				{
					return arguments;
				}
				depth--;
			}
			else if (token.IsPunctuator(",") && depth == 0)
			{
				arguments.Add([]);
				continue;
			}
			arguments[^1].Add(token);
		}
		throw new MslSyntaxException("Unclosed macro argument list.");
	}

	private static List<MslToken> Paste(List<MslToken> tokens, int line)
	{
		List<MslToken> result = new(tokens.Count);
		for (int i = 0; i < tokens.Count; i++)
		{
			if (tokens[i].IsPunctuator("##") && result.Count > 0 && i + 1 < tokens.Count)
			{
				MslToken left = result[^1];
				result.RemoveAt(result.Count - 1);
				List<MslToken> pasted = [];
				LexLine(left.Text + tokens[i + 1].Text, line, pasted);
				result.AddRange(pasted);
				i++;
				continue;
			}
			result.Add(tokens[i]);
		}
		return result;
	}

	private static string RemoveComments(string source)
	{
		StringBuilder builder = new(source.Length);
		int i = 0;
		while (i < source.Length)
		{
			char c = source[i];
			if (c == '/' && i + 1 < source.Length && source[i + 1] == '/')
			{
				while (i < source.Length && source[i] != '\n')
				{
					i++;
				}
			}
			else if (c == '/' && i + 1 < source.Length && source[i + 1] == '*')
			{
				i += 2;
				while (i < source.Length && !(source[i] == '*' && i + 1 < source.Length && source[i + 1] == '/'))
				{
					if (source[i] == '\n')
					{
						builder.Append('\n');
					}
					i++;
				}
				i += 2;
				builder.Append(' ');
			}
			else
			{
				builder.Append(c);
				i++;
			}
		}
		return builder.ToString();
	}

	private static void LexLine(string line, int lineNumber, List<MslToken> tokens)
	{
		int i = 0;
		while (i < line.Length)
		{
			char c = line[i];
			if (char.IsWhiteSpace(c))
			{
				i++;
				continue;
			}
			if (char.IsLetter(c) || c == '_')
			{
				int start = i;
				while (i < line.Length && (char.IsLetterOrDigit(line[i]) || line[i] == '_'))
				{
					i++;
				}
				tokens.Add(new MslToken(MslTokenKind.Identifier, line[start..i], lineNumber));
				continue;
			}
			if (char.IsDigit(c) || (c == '.' && i + 1 < line.Length && char.IsDigit(line[i + 1])))
			{
				tokens.Add(new MslToken(MslTokenKind.Number, ReadNumber(line, ref i), lineNumber));
				continue;
			}
			string? punctuator = null;
			foreach (string candidate in Punctuators)
			{
				if (string.CompareOrdinal(line, i, candidate, 0, candidate.Length) == 0)
				{
					punctuator = candidate;
					break;
				}
			}
			if (punctuator is null)
			{
				throw new MslSyntaxException($"Unexpected character '{c}' on line {lineNumber}.");
			}
			tokens.Add(new MslToken(MslTokenKind.Punctuator, punctuator, lineNumber));
			i += punctuator.Length;
		}
	}

	private static string ReadNumber(string line, ref int i)
	{
		int start = i;
		if (line[i] == '0' && i + 1 < line.Length && (line[i + 1] == 'x' || line[i + 1] == 'X'))
		{
			i += 2;
			while (i < line.Length && Uri.IsHexDigit(line[i]))
			{
				i++;
			}
		}
		else
		{
			while (i < line.Length && (char.IsDigit(line[i]) || line[i] == '.'))
			{
				i++;
			}
			if (i < line.Length && (line[i] == 'e' || line[i] == 'E'))
			{
				i++;
				if (i < line.Length && (line[i] == '+' || line[i] == '-'))
				{
					i++;
				}
				while (i < line.Length && char.IsDigit(line[i]))
				{
					i++;
				}
			}
		}
		while (i < line.Length && line[i] is 'u' or 'U' or 'l' or 'L' or 'f' or 'F' or 'h' or 'H')
		{
			i++;
		}
		return line[start..i];
	}
}
