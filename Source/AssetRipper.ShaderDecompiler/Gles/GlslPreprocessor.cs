using System.Globalization;
using System.Text;

namespace AssetRipper.ShaderDecompiler.Gles;

/// <summary>
/// A GLSL preprocessor for the directives Unity's GLSL programs use: #define (object and function-like), #undef,
/// #if/#ifdef/#ifndef/#elif/#else/#endif, #version and #extension.
/// </summary>
/// <remarks>
/// Unity stores both stages of a GLSL program in one text, inside <c>#ifdef VERTEX</c> and <c>#ifdef FRAGMENT</c>, so preprocessing
/// with one stage macro defined selects that stage. Identifiers in #if expressions that are not macros count as 0, as in C.
/// #pragma and #line are dropped. Macro expansion is limited in depth and in the number of tokens it produces, so that a malformed
/// program fails to translate instead of exhausting the stack or the memory.
/// </remarks>
internal sealed class GlslPreprocessor
{
	/// <summary>
	/// The number of tokens macro expansion may produce for each character of the source, on top of <see cref="MinimumExpansionBudget"/>.
	/// </summary>
	private const int ExpansionBudgetPerCharacter = 16;

	/// <summary>
	/// The number of tokens macro expansion may always produce.
	/// </summary>
	private const long MinimumExpansionBudget = 1 << 20;

	private readonly Dictionary<string, GlslMacro> macros = new(StringComparer.Ordinal);
	private readonly List<string> extensions = [];
	private int version = 100;
	private bool isEs;
	private int expansionDepth;
	private long expansionBudget;

	/// <summary>
	/// One level of conditional compilation.
	/// </summary>
	/// <param name="ParentActive">Whether the enclosing level is active.</param>
	/// <param name="Active">Whether the current branch is active.</param>
	/// <param name="Taken">Whether any branch of this level was taken.</param>
	private readonly record struct Conditional(bool ParentActive, bool Active, bool Taken);

	/// <summary>
	/// Preprocesses <paramref name="source"/>.
	/// </summary>
	/// <param name="source">The GLSL text.</param>
	/// <param name="defines">Object-like macros defined to 1 before the first line, such as VERTEX.</param>
	/// <exception cref="GlslTranslationException">A directive is malformed or an active #error is reached.</exception>
	public static GlslPreprocessorResult Process(string source, IEnumerable<string> defines)
	{
		GlslPreprocessor preprocessor = new();
		foreach (string define in defines)
		{
			preprocessor.macros[define] = new GlslMacro(define, null, ["1"]);
		}
		foreach (string extension in GlesFramebufferFetch.ExtensionMacros)
		{
			// A program that names a framebuffer fetch extension was compiled to use it; see GlesFramebufferFetch.
			if (source.Contains(extension, StringComparison.Ordinal))
			{
				preprocessor.macros[extension] = new GlslMacro(extension, null, ["1"]);
			}
		}
		string text = preprocessor.Run(source);
		return new GlslPreprocessorResult(text, preprocessor.version, preprocessor.isEs, preprocessor.extensions);
	}

	private string Run(string source)
	{
		string code = RemoveComments(source.Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\\\n", string.Empty, StringComparison.Ordinal));
		expansionBudget = MinimumExpansionBudget + (long)ExpansionBudgetPerCharacter * code.Length;
		StringBuilder output = new(code.Length);
		Stack<Conditional> conditions = new();
		bool active = true;
		foreach (string line in code.Split('\n'))
		{
			string trimmed = line.TrimStart();
			if (trimmed.StartsWith('#'))
			{
				active = HandleDirective(trimmed[1..].TrimStart(), conditions, active);
				output.Append('\n');
				continue;
			}
			if (active)
			{
				output.Append(string.Concat(Expand(Tokenize(line), new HashSet<string>(StringComparer.Ordinal)))).Append('\n');
			}
			else
			{
				output.Append('\n');
			}
		}
		if (conditions.Count > 0)
		{
			throw new GlslTranslationException("Unterminated #if.");
		}
		return output.ToString();
	}

	private bool HandleDirective(string directive, Stack<Conditional> conditions, bool active)
	{
		int nameEnd = 0;
		while (nameEnd < directive.Length && (char.IsLetterOrDigit(directive[nameEnd]) || directive[nameEnd] == '_'))
		{
			nameEnd++;
		}
		string name = directive[..nameEnd];
		string rest = directive[nameEnd..].Trim();
		switch (name)
		{
			case "if":
				{
					bool value = active && Evaluate(rest);
					conditions.Push(new Conditional(active, value, value));
					return value;
				}
			case "ifdef":
			case "ifndef":
				{
					bool defined = macros.ContainsKey(FirstIdentifier(rest));
					bool value = active && (name == "ifdef" ? defined : !defined);
					conditions.Push(new Conditional(active, value, value));
					return value;
				}
			case "elif":
				{
					Conditional top = PopConditional(conditions, name);
					bool value = top.ParentActive && !top.Taken && Evaluate(rest);
					conditions.Push(new Conditional(top.ParentActive, value, top.Taken || value));
					return value;
				}
			case "else":
				{
					Conditional top = PopConditional(conditions, name);
					bool value = top.ParentActive && !top.Taken;
					conditions.Push(new Conditional(top.ParentActive, value, true));
					return value;
				}
			case "endif":
				return PopConditional(conditions, name).ParentActive;
		}

		if (!active)
		{
			return false;
		}
		switch (name)
		{
			case "define":
				Define(rest);
				break;
			case "undef":
				macros.Remove(FirstIdentifier(rest));
				break;
			case "version":
				ReadVersion(rest);
				break;
			case "extension":
				extensions.Add(FirstIdentifier(rest));
				break;
			case "error":
				throw new GlslTranslationException($"#error {rest}");
		}
		return true;
	}

	private static Conditional PopConditional(Stack<Conditional> conditions, string directive)
	{
		if (conditions.Count == 0)
		{
			throw new GlslTranslationException($"#{directive} without #if.");
		}
		return conditions.Pop();
	}

	private void ReadVersion(string text)
	{
		string[] parts = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
		if (parts.Length > 0 && int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int number))
		{
			version = number;
			isEs = (parts.Length > 1 && parts[1] == "es") || number == 100;
			macros["__VERSION__"] = new GlslMacro("__VERSION__", null, [parts[0]]);
			if (isEs)
			{
				macros["GL_ES"] = new GlslMacro("GL_ES", null, ["1"]);
				macros["GL_FRAGMENT_PRECISION_HIGH"] = new GlslMacro("GL_FRAGMENT_PRECISION_HIGH", null, ["1"]);
			}
		}
	}

	private void Define(string text)
	{
		List<string> tokens = Tokenize(text);
		if (tokens.Count == 0 || !IsIdentifier(tokens[0]))
		{
			throw new GlslTranslationException($"Malformed #define {text}");
		}
		string name = tokens[0];
		if (tokens.Count > 1 && tokens[1] == "(")
		{
			List<string> parameters = [];
			int i = 2;
			for (; i < tokens.Count && tokens[i] != ")"; i++)
			{
				if (IsIdentifier(tokens[i]))
				{
					parameters.Add(tokens[i]);
				}
			}
			macros[name] = new GlslMacro(name, parameters, Trim(tokens.Skip(i + 1).ToList()));
		}
		else
		{
			macros[name] = new GlslMacro(name, null, Trim(tokens.Skip(1).ToList()));
		}
	}

	private static List<string> Trim(List<string> tokens)
	{
		int start = 0;
		int end = tokens.Count;
		while (start < end && string.IsNullOrWhiteSpace(tokens[start]))
		{
			start++;
		}
		while (end > start && string.IsNullOrWhiteSpace(tokens[end - 1]))
		{
			end--;
		}
		return tokens.GetRange(start, end - start);
	}

	/// <summary>
	/// Expands macros in <paramref name="tokens"/>. Macros in <paramref name="disabled"/> are being expanded already and stay as they are.
	/// </summary>
	private List<string> Expand(List<string> tokens, HashSet<string> disabled)
	{
		expansionDepth++;
		if (expansionDepth > GlslParser.MaxDepth)
		{
			throw new GlslTranslationException($"Macros expand inside each other more than {GlslParser.MaxDepth} levels deep.");
		}
		List<string> output = new(tokens.Count);
		int i = 0;
		while (i < tokens.Count)
		{
			string token = tokens[i];
			if (IsIdentifier(token) && !disabled.Contains(token) && macros.TryGetValue(token, out GlslMacro? macro))
			{
				HashSet<string> inner = new(disabled, StringComparer.Ordinal);
				inner.Add(token);
				if (macro.Parameters is null)
				{
					output.AddRange(Expand(macro.Body.ToList(), inner));
					i++;
					continue;
				}
				if (TryReadArguments(tokens, i + 1, out List<List<string>> arguments, out int next))
				{
					List<string> substituted = [];
					foreach (string bodyToken in macro.Body)
					{
						int parameter = IndexOf(macro.Parameters, bodyToken);
						if (parameter >= 0 && parameter < arguments.Count)
						{
							substituted.AddRange(Expand(arguments[parameter], disabled));
						}
						else
						{
							substituted.Add(bodyToken);
						}
					}
					output.AddRange(Expand(substituted, inner));
					i = next;
					continue;
				}
			}
			output.Add(token);
			i++;
		}
		expansionDepth--;
		// Every level counts the tokens it returns, so nested expansions count more than once; the budget allows for that.
		expansionBudget -= output.Count;
		if (expansionBudget < 0)
		{
			throw new GlslTranslationException("Macro expansion produces far more text than the program has.");
		}
		return output;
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

	/// <summary>
	/// Reads the parenthesized arguments of a function-like macro invocation that starts at <paramref name="start"/> (after optional whitespace).
	/// </summary>
	private static bool TryReadArguments(List<string> tokens, int start, out List<List<string>> arguments, out int next)
	{
		arguments = [];
		next = start;
		int i = start;
		while (i < tokens.Count && string.IsNullOrWhiteSpace(tokens[i]))
		{
			i++;
		}
		if (i >= tokens.Count || tokens[i] != "(")
		{
			return false;
		}
		int depth = 0;
		List<string> current = [];
		for (; i < tokens.Count; i++)
		{
			string token = tokens[i];
			if (token == "(")
			{
				depth++;
				if (depth == 1)
				{
					continue;
				}
			}
			else if (token == ")")
			{
				depth--;
				if (depth == 0)
				{
					arguments.Add(Trim(current));
					next = i + 1;
					if (arguments.Count == 1 && arguments[0].Count == 0)
					{
						arguments.Clear();
					}
					return true;
				}
			}
			else if (token == "," && depth == 1)
			{
				arguments.Add(Trim(current));
				current = [];
				continue;
			}
			current.Add(token);
		}
		return false;
	}

	private bool Evaluate(string expression)
	{
		List<string> tokens = Tokenize(expression);
		List<string> resolved = [];
		for (int i = 0; i < tokens.Count; i++)
		{
			if (tokens[i] != "defined")
			{
				resolved.Add(tokens[i]);
				continue;
			}
			int j = i + 1;
			while (j < tokens.Count && string.IsNullOrWhiteSpace(tokens[j]))
			{
				j++;
			}
			bool parenthesized = j < tokens.Count && tokens[j] == "(";
			if (parenthesized)
			{
				j++;
				while (j < tokens.Count && string.IsNullOrWhiteSpace(tokens[j]))
				{
					j++;
				}
			}
			if (j >= tokens.Count || !IsIdentifier(tokens[j]))
			{
				throw new GlslTranslationException($"Malformed defined() in #if {expression}");
			}
			resolved.Add(macros.ContainsKey(tokens[j]) ? "1" : "0");
			if (parenthesized)
			{
				j++;
				while (j < tokens.Count && tokens[j] != ")")
				{
					j++;
				}
			}
			i = j;
		}
		List<string> expanded = Expand(resolved, new HashSet<string>(StringComparer.Ordinal)).Where(t => !string.IsNullOrWhiteSpace(t)).ToList();
		int position = 0;
		long value = GlslConstantExpression.Evaluate(expanded, ref position);
		if (position != expanded.Count)
		{
			throw new GlslTranslationException($"Cannot evaluate #if {expression}");
		}
		return value != 0;
	}

	private static string FirstIdentifier(string text)
	{
		List<string> tokens = Tokenize(text);
		return tokens.FirstOrDefault(IsIdentifier) ?? string.Empty;
	}

	/// <summary>
	/// Whether a preprocessing token is an identifier.
	/// </summary>
	public static bool IsIdentifier(string token)
	{
		return token.Length > 0 && (char.IsAsciiLetter(token[0]) || token[0] == '_');
	}

	/// <summary>
	/// Splits a line into preprocessing tokens: identifiers, numbers, operators and whitespace runs, so that joining them gives the line back.
	/// </summary>
	public static List<string> Tokenize(string line)
	{
		List<string> tokens = [];
		int i = 0;
		while (i < line.Length)
		{
			char c = line[i];
			int start = i;
			if (char.IsWhiteSpace(c))
			{
				while (i < line.Length && char.IsWhiteSpace(line[i]))
				{
					i++;
				}
			}
			else if (char.IsAsciiLetter(c) || c == '_')
			{
				while (i < line.Length && (char.IsAsciiLetterOrDigit(line[i]) || line[i] == '_'))
				{
					i++;
				}
			}
			else if (char.IsAsciiDigit(c) || (c == '.' && i + 1 < line.Length && char.IsAsciiDigit(line[i + 1])))
			{
				while (i < line.Length && (char.IsAsciiLetterOrDigit(line[i]) || line[i] == '.' || line[i] == '_'
					|| ((line[i] == '+' || line[i] == '-') && (line[i - 1] == 'e' || line[i - 1] == 'E') && !IsHex(line, start))))
				{
					i++;
				}
			}
			else
			{
				i += MatchOperator(line, i);
			}
			tokens.Add(line[start..i]);
		}
		return tokens;
	}

	private static bool IsHex(string line, int start)
	{
		return start + 1 < line.Length && line[start] == '0' && (line[start + 1] == 'x' || line[start + 1] == 'X');
	}

	private static int MatchOperator(string line, int i)
	{
		if (i + 1 < line.Length)
		{
			string pair = line.Substring(i, 2);
			if (pair is "&&" or "||" or "==" or "!=" or "<=" or ">=" or "<<" or ">>" or "##")
			{
				return 2;
			}
		}
		return 1;
	}

	/// <summary>
	/// Removes // and /* */ comments. Block comments keep their line breaks, so line numbers stay the same.
	/// </summary>
	public static string RemoveComments(string source)
	{
		StringBuilder builder = new(source.Length);
		int i = 0;
		while (i < source.Length)
		{
			if (source[i] == '/' && i + 1 < source.Length && source[i + 1] == '/')
			{
				while (i < source.Length && source[i] != '\n')
				{
					i++;
				}
			}
			else if (source[i] == '/' && i + 1 < source.Length && source[i + 1] == '*')
			{
				i += 2;
				builder.Append(' ');
				while (i < source.Length && !(source[i] == '*' && i + 1 < source.Length && source[i + 1] == '/'))
				{
					if (source[i] == '\n')
					{
						builder.Append('\n');
					}
					i++;
				}
				i += 2;
			}
			else
			{
				builder.Append(source[i]);
				i++;
			}
		}
		return builder.ToString();
	}
}
