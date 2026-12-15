using AssetRipper.ShaderDecompiler.Metal;
using System.Text;

namespace AssetRipper.ShaderDecompiler.Metal.Syntax;

/// <summary>
/// A recursive descent parser for the subset of the Metal Shading Language that Unity's shader compilers emit.
/// </summary>
/// <remarks>
/// <para>
/// It covers what HLSLcc and SPIRV-Cross write for Unity: structs with attributes, template helper functions, global
/// constants, the stage entry function and C-style statements and expressions. It is not a C++ parser: classes,
/// namespaces, lambdas and operator overloads are not supported.
/// </para>
/// <para>
/// Declarations and expressions are told apart by trying to read a type followed by a name; a parenthesized type is a
/// cast only when its name is a known type (a built-in, a struct or alias declared earlier, or a template parameter) or
/// it has an address space or pointer.
/// </para>
/// <para>
/// Nesting is limited to <see cref="MaxDepth"/> levels: statements, nested expressions and template arguments while parsing,
/// and the height of every expression tree, which also grows with chains such as <c>a + b + c</c>. Unity's compilers nest far
/// less. The limit turns a malformed program into a syntax error instead of a stack overflow, here and in the translation,
/// which recurses over the same trees.
/// </para>
/// </remarks>
internal sealed class MslParser
{
	/// <summary>
	/// The deepest nesting of statements, expressions and template arguments, and the tallest expression tree, the parser accepts.
	/// </summary>
	public const int MaxDepth = 128;

	private static readonly HashSet<string> AddressSpaces = new(StringComparer.Ordinal)
	{
		"constant", "device", "thread", "threadgroup", "threadgroup_imageblock", "ray_data", "object_data",
	};

	private static readonly HashSet<string> StorageQualifiers = new(StringComparer.Ordinal)
	{
		"static", "constexpr", "inline", "volatile", "extern", "register",
	};

	private static readonly HashSet<string> StageQualifiers = new(StringComparer.Ordinal)
	{
		"vertex", "fragment", "kernel",
	};

	private static readonly HashSet<string> TemplateFunctions = new(StringComparer.Ordinal)
	{
		"as_type", "static_cast", "reinterpret_cast", "const_cast",
	};

	private static readonly HashSet<string> StatementKeywords = new(StringComparer.Ordinal)
	{
		"if", "else", "for", "while", "do", "switch", "case", "default", "break", "continue", "return",
	};

	private static readonly Dictionary<string, int> BinaryPrecedence = new(StringComparer.Ordinal)
	{
		["||"] = 1,
		["&&"] = 2,
		["|"] = 3,
		["^"] = 4,
		["&"] = 5,
		["=="] = 6,
		["!="] = 6,
		["<"] = 7,
		[">"] = 7,
		["<="] = 7,
		[">="] = 7,
		["<<"] = 8,
		[">>"] = 8,
		["+"] = 9,
		["-"] = 9,
		["*"] = 10,
		["/"] = 10,
		["%"] = 10,
	};

	private static readonly HashSet<string> AssignmentOperators = new(StringComparer.Ordinal)
	{
		"=", "+=", "-=", "*=", "/=", "%=", "&=", "|=", "^=", "<<=", ">>=",
	};

	private readonly List<MslToken> tokens;
	private readonly HashSet<string> typeNames = new(StringComparer.Ordinal);
	private int position;
	private int nesting;

	/// <summary>
	/// The height of the tree the last expression method returned: 1 for a leaf, one more than the tallest operand otherwise.
	/// </summary>
	private int height;

	private MslParser(List<MslToken> tokens)
	{
		this.tokens = tokens;
	}

	/// <summary>
	/// Parses MSL source.
	/// </summary>
	/// <exception cref="MslSyntaxException">The source is not in the supported subset.</exception>
	public static MslProgram Parse(string source)
	{
		return new MslParser(MslLexer.Tokenize(source)).ParseProgram();
	}

	/// <summary>
	/// Whether <paramref name="name"/> is a built-in scalar, vector, matrix, texture or sampler type name.
	/// </summary>
	public static bool IsBuiltinTypeName(string name)
	{
		return MslTypeNames.TryParseNumeric(name, out _) || name.StartsWith("texture", StringComparison.Ordinal) || name.StartsWith("depth", StringComparison.Ordinal)
			|| name is "sampler" or "void" or "vec" or "matrix" or "array" or "half" or "size_t" or "ptrdiff_t";
	}

	private MslToken Current => tokens[position];

	private MslToken Peek(int offset)
	{
		return tokens[Math.Min(position + offset, tokens.Count - 1)];
	}

	private bool AtEnd => Current.Kind == MslTokenKind.End;

	private MslToken Advance()
	{
		MslToken token = Current;
		if (!AtEnd)
		{
			position++;
		}
		return token;
	}

	private bool Accept(string punctuator)
	{
		if (Current.IsPunctuator(punctuator))
		{
			position++;
			return true;
		}
		return false;
	}

	private bool AcceptKeyword(string keyword)
	{
		if (Current.IsIdentifier(keyword))
		{
			position++;
			return true;
		}
		return false;
	}

	private void Expect(string punctuator)
	{
		if (!Accept(punctuator))
		{
			throw Error($"Expected '{punctuator}'");
		}
	}

	private string ExpectIdentifier()
	{
		if (Current.Kind != MslTokenKind.Identifier)
		{
			throw Error("Expected a name");
		}
		return Advance().Text;
	}

	private MslSyntaxException Error(string message)
	{
		return new($"{message} at {Current}.");
	}

	/// <summary>
	/// Enters one level of nesting; the caller decrements <see cref="nesting"/> when it leaves.
	/// </summary>
	private void Enter()
	{
		nesting++;
		if (nesting > MaxDepth)
		{
			throw Error($"Nesting deeper than {MaxDepth} levels");
		}
	}

	/// <summary>
	/// Records the height of the expression being returned.
	/// </summary>
	private void SetHeight(int value)
	{
		if (value > MaxDepth)
		{
			throw Error($"An expression nested deeper than {MaxDepth} levels");
		}
		height = value;
	}

	private MslProgram ParseProgram()
	{
		List<MslDeclaration> declarations = [];
		while (!AtEnd)
		{
			if (Accept(";"))
			{
				continue;
			}
			if (AcceptKeyword("using"))
			{
				if (AcceptKeyword("namespace"))
				{
					SkipPast(";");
					continue;
				}
				string aliasName = ExpectIdentifier();
				Expect("=");
				MslTypeReference aliased = ParseType();
				Expect(";");
				typeNames.Add(aliasName);
				declarations.Add(new MslTypeAliasDeclaration(aliasName, aliased));
				continue;
			}
			if (AcceptKeyword("typedef"))
			{
				MslTypeReference aliased = ParseType();
				string aliasName = ExpectIdentifier();
				Expect(";");
				typeNames.Add(aliasName);
				declarations.Add(new MslTypeAliasDeclaration(aliasName, aliased));
				continue;
			}
			if (Current.IsIdentifier("struct") && Peek(1).Kind == MslTokenKind.Identifier && (Peek(2).IsPunctuator("{") || Peek(2).IsPunctuator(";")))
			{
				declarations.Add(ParseStruct());
				continue;
			}
			if (AcceptKeyword("template"))
			{
				declarations.Add(ParseTemplate());
				continue;
			}
			declarations.Add(ParseFunctionOrGlobal([]));
		}
		return new MslProgram(declarations);
	}

	private void SkipPast(string punctuator)
	{
		while (!AtEnd && !Accept(punctuator))
		{
			Advance();
		}
	}

	private MslStructDeclaration ParseStruct()
	{
		AcceptKeyword("struct");
		string name = ExpectIdentifier();
		typeNames.Add(name);
		List<MslDeclarationStatement> members = [];
		if (Accept(";"))
		{
			return new MslStructDeclaration(name, members);
		}
		Expect("{");
		while (!Accept("}"))
		{
			if (AtEnd)
			{
				throw Error($"Unclosed struct {name}");
			}
			if (Accept(";"))
			{
				continue;
			}
			members.Add(ParseDeclaration([]));
			Expect(";");
		}
		Expect(";");
		return new MslStructDeclaration(name, members);
	}

	/// <summary>
	/// Parses what follows <c>template</c>: a template function, a template struct or an explicit specialization.
	/// </summary>
	/// <remarks>
	/// Type parameters (<c>typename T</c>, <c>class T</c>) are bound when the function is translated. Value parameters
	/// (<c>size_t Num</c>, <c>int Cols</c>) are accepted but not bound, so a function that uses one in its body leaves it unknown.
	/// </remarks>
	private MslDeclaration ParseTemplate()
	{
		Expect("<");
		List<string> parameters = [];
		List<string> typeParameters = [];
		if (!Current.IsPunctuator(">"))
		{
			do
			{
				string name;
				if (AcceptKeyword("typename") || AcceptKeyword("class"))
				{
					name = ExpectIdentifier();
					typeParameters.Add(name);
					typeNames.Add(name);
				}
				else
				{
					// A value parameter such as "size_t Num".
					ParseType();
					name = ExpectIdentifier();
				}
				parameters.Add(name);
			}
			while (Accept(","));
		}
		ExpectTemplateClose();
		try
		{
			if (Current.IsIdentifier("struct") && Peek(1).Kind == MslTokenKind.Identifier && Peek(2).IsPunctuator("{"))
			{
				return ParseTemplateStruct(parameters);
			}
			if (ParseFunctionOrGlobal(typeParameters) is not MslFunctionDeclaration function)
			{
				throw Error("Only template functions and structs are supported");
			}
			return parameters.Count == 0 ? new MslTemplateSpecializationDeclaration(function) : function;
		}
		finally
		{
			foreach (string name in typeParameters)
			{
				typeNames.Remove(name);
			}
		}
	}

	/// <summary>
	/// Reads a template struct, keeping its name and skipping its body, whose member functions are not translated.
	/// </summary>
	private MslTemplateStructDeclaration ParseTemplateStruct(IReadOnlyList<string> parameters)
	{
		AcceptKeyword("struct");
		string name = ExpectIdentifier();
		typeNames.Add(name);
		Expect("{");
		int depth = 1;
		while (depth > 0)
		{
			if (AtEnd)
			{
				throw Error($"Unclosed struct {name}");
			}
			MslToken token = Advance();
			if (token.IsPunctuator("{"))
			{
				depth++;
			}
			else if (token.IsPunctuator("}"))
			{
				depth--;
			}
		}
		Expect(";");
		return new MslTemplateStructDeclaration(name, parameters);
	}

	private MslDeclaration ParseFunctionOrGlobal(IReadOnlyList<string> templateParameters)
	{
		int start = position;
		string stage = string.Empty;
		// Function attributes such as [[early_fragment_tests]] or [[patch(triangle, 3)]] come before or after the qualifiers.
		List<MslAttribute> attributes = ParseAttributes();
		while (Current.Kind == MslTokenKind.Identifier && (StageQualifiers.Contains(Current.Text) || StorageQualifiers.Contains(Current.Text)))
		{
			string qualifier = Advance().Text;
			if (StageQualifiers.Contains(qualifier))
			{
				stage = qualifier;
			}
			attributes.AddRange(ParseAttributes());
		}
		attributes.AddRange(ParseAttributes());
		MslTypeReference type = ParseType();
		if (Current.Kind == MslTokenKind.Identifier && Peek(1).IsPunctuator("("))
		{
			string name = Advance().Text;
			if (!IsFunctionParameterList())
			{
				// A global with constructor arguments, such as "constexpr sampler s(filter::linear)".
				position = start;
				MslDeclarationStatement constructed = ParseDeclaration([]);
				Expect(";");
				return new MslGlobalVariableDeclaration(constructed);
			}
			List<MslParameter> parameters = ParseParameters();
			attributes.AddRange(ParseAttributes());
			MslBlockStatement? body = null;
			if (!Accept(";"))
			{
				body = ParseBlock();
			}
			return new MslFunctionDeclaration(stage, type, name, parameters, body, templateParameters, attributes);
		}

		position = start;
		MslDeclarationStatement declaration = ParseDeclaration([]);
		Expect(";");
		return new MslGlobalVariableDeclaration(declaration);
	}

	/// <summary>
	/// Whether the parenthesis at the current position opens a parameter list rather than constructor arguments.
	/// </summary>
	private bool IsFunctionParameterList()
	{
		MslToken next = Peek(1);
		if (next.IsPunctuator(")"))
		{
			return true;
		}
		int saved = position;
		position++;
		try
		{
			if (Current.Kind == MslTokenKind.Identifier && (Current.Text is "const" or "volatile" || AddressSpaces.Contains(Current.Text)))
			{
				return true;
			}
			// A parameter is a type followed by its name; constructor arguments such as "filter::linear" are not.
			return TryParseType(out MslTypeReference? type) && type is not null && Current.Kind == MslTokenKind.Identifier;
		}
		finally
		{
			position = saved;
		}
	}

	private List<MslParameter> ParseParameters()
	{
		Expect("(");
		List<MslParameter> parameters = [];
		if (Accept(")"))
		{
			return parameters;
		}
		if (Current.IsIdentifier("void") && Peek(1).IsPunctuator(")"))
		{
			position += 2;
			return parameters;
		}
		do
		{
			MslTypeReference type = ParseType();
			MslDeclarator declarator = Current.Kind == MslTokenKind.Identifier
				? ParseDeclarator(allowInitializer: true)
				: new MslDeclarator(string.Empty, [], ParseAttributes(), null, false);
			parameters.Add(new MslParameter(type, declarator));
		}
		while (Accept(","));
		Expect(")");
		return parameters;
	}

	private MslDeclarationStatement ParseDeclaration(IReadOnlyList<string> leadingQualifiers)
	{
		List<string> qualifiers = [.. leadingQualifiers];
		while (Current.Kind == MslTokenKind.Identifier && StorageQualifiers.Contains(Current.Text))
		{
			qualifiers.Add(Advance().Text);
		}
		MslTypeReference type = ParseType();
		List<MslDeclarator> declarators = [ParseDeclarator(allowInitializer: true)];
		while (Accept(","))
		{
			declarators.Add(ParseDeclarator(allowInitializer: true));
		}
		return new MslDeclarationStatement(type, declarators, qualifiers);
	}

	private MslDeclarator ParseDeclarator(bool allowInitializer)
	{
		string name = ExpectIdentifier();
		List<MslExpression?> dimensions = [];
		while (Current.IsPunctuator("[") && !Peek(1).IsPunctuator("["))
		{
			Advance();
			dimensions.Add(Current.IsPunctuator("]") ? null : ParseExpression());
			Expect("]");
		}
		List<MslAttribute> attributes = ParseAttributes();
		MslExpression? initializer = null;
		bool constructor = false;
		if (allowInitializer)
		{
			if (Accept("="))
			{
				initializer = Current.IsPunctuator("{") ? ParseInitializerList() : ParseAssignment();
			}
			else if (Current.IsPunctuator("("))
			{
				Advance();
				List<MslExpression> arguments = ParseArguments();
				initializer = new MslCallExpression(new MslIdentifierExpression(name), [], arguments);
				constructor = true;
			}
			else if (Current.IsPunctuator("{"))
			{
				initializer = ParseInitializerList();
			}
		}
		return new MslDeclarator(name, dimensions, attributes, initializer, constructor);
	}

	private List<MslAttribute> ParseAttributes()
	{
		List<MslAttribute> attributes = [];
		while (Current.IsPunctuator("[") && Peek(1).IsPunctuator("["))
		{
			position += 2;
			while (true)
			{
				string name = ExpectIdentifier();
				while (Accept("::"))
				{
					name += "::" + ExpectIdentifier();
				}
				List<string> arguments = [];
				if (Accept("("))
				{
					StringBuilder argument = new();
					int depth = 0;
					while (true)
					{
						if (AtEnd)
						{
							throw Error("Unclosed attribute");
						}
						MslToken token = Advance();
						if (token.IsPunctuator("("))
						{
							depth++;
						}
						else if (token.IsPunctuator(")"))
						{
							if (depth == 0)
							{
								break;
							}
							depth--;
						}
						else if (token.IsPunctuator(",") && depth == 0)
						{
							arguments.Add(argument.ToString());
							argument.Clear();
							continue;
						}
						argument.Append(token.Text);
					}
					if (argument.Length > 0 || arguments.Count > 0)
					{
						arguments.Add(argument.ToString());
					}
				}
				attributes.Add(new MslAttribute(name, arguments));
				if (!Accept(","))
				{
					break;
				}
			}
			Expect("]");
			Expect("]");
		}
		return attributes;
	}

	private MslTypeReference ParseType()
	{
		if (!TryParseType(out MslTypeReference? type, strict: false) || type is null)
		{
			throw Error("Expected a type");
		}
		return type;
	}

	private bool TryParseType(out MslTypeReference? type, bool strict = false)
	{
		type = null;
		int start = position;
		string addressSpace = string.Empty;
		bool isConst = false;
		while (Current.Kind == MslTokenKind.Identifier)
		{
			if (Current.Text is "const" or "volatile")
			{
				isConst |= Current.Text == "const";
				Advance();
			}
			else if (AddressSpaces.Contains(Current.Text))
			{
				addressSpace = Advance().Text;
			}
			else if (Current.Text == "struct" || Current.Text == "typename")
			{
				Advance();
			}
			else
			{
				break;
			}
		}
		if (Current.Kind != MslTokenKind.Identifier || StatementKeywords.Contains(Current.Text))
		{
			position = start;
			return false;
		}
		string name = Advance().Text;
		while (Current.IsPunctuator("::") && Peek(1).Kind == MslTokenKind.Identifier)
		{
			Advance();
			name += "::" + Advance().Text;
		}
		name = StripMetalNamespace(name);

		List<MslTypeReference> arguments = [];
		if (Current.IsPunctuator("<"))
		{
			int saved = position;
			if (!TryParseTemplateArguments(arguments))
			{
				position = saved;
				arguments.Clear();
			}
		}

		int pointers = 0;
		bool isReference = false;
		while (true)
		{
			if (Current.IsIdentifier("const"))
			{
				isConst = true;
				Advance();
			}
			else if (Current.IsPunctuator("*"))
			{
				pointers++;
				Advance();
			}
			else if (Current.IsPunctuator("&"))
			{
				isReference = true;
				Advance();
			}
			else
			{
				break;
			}
		}

		// A qualified name such as simd_vote::vote_t names a type of a namespace or struct, which the program does not declare.
		if (strict && !typeNames.Contains(name) && !IsBuiltinTypeName(name) && addressSpace.Length == 0 && pointers == 0 && !name.Contains("::", StringComparison.Ordinal))
		{
			position = start;
			return false;
		}
		type = new MslTypeReference(name, arguments, addressSpace, isConst, pointers, isReference);
		return true;
	}

	private bool TryParseTemplateArguments(List<MslTypeReference> arguments)
	{
		Advance();
		Enter();
		try
		{
			while (true)
			{
				if (Current.Kind == MslTokenKind.Number)
				{
					arguments.Add(MslTypeReference.Named(Advance().Text));
				}
				else if (TryParseType(out MslTypeReference? argument) && argument is not null)
				{
					arguments.Add(argument);
				}
				else
				{
					return false;
				}
				if (Accept(","))
				{
					continue;
				}
				return TryTemplateClose();
			}
		}
		finally
		{
			nesting--;
		}
	}

	private bool TryTemplateClose()
	{
		if (Accept(">"))
		{
			return true;
		}
		if (Current.IsPunctuator(">>"))
		{
			// Close one level and leave the second '>' for the outer argument list.
			tokens[position] = new MslToken(MslTokenKind.Punctuator, ">", Current.Line);
			return true;
		}
		return false;
	}

	private void ExpectTemplateClose()
	{
		if (!TryTemplateClose())
		{
			throw Error("Expected '>'");
		}
	}

	private static string StripMetalNamespace(string name)
	{
		return name.StartsWith("metal::", StringComparison.Ordinal) ? name["metal::".Length..] : name;
	}

	private MslBlockStatement ParseBlock()
	{
		Expect("{");
		List<MslStatement> statements = [];
		while (!Accept("}"))
		{
			if (AtEnd)
			{
				throw Error("Unclosed block");
			}
			statements.Add(ParseStatement());
		}
		return new MslBlockStatement(statements);
	}

	private MslStatement ParseStatement()
	{
		Enter();
		MslStatement statement = ParseNestedStatement();
		nesting--;
		return statement;
	}

	private MslStatement ParseNestedStatement()
	{
		if (Current.IsPunctuator("{"))
		{
			return ParseBlock();
		}
		if (Accept(";"))
		{
			return new MslJumpStatement(string.Empty);
		}
		if (Current.Kind == MslTokenKind.Identifier)
		{
			switch (Current.Text)
			{
				case "if":
					{
						Advance();
						Expect("(");
						MslExpression condition = ParseExpression();
						Expect(")");
						MslStatement then = ParseStatement();
						MslStatement? otherwise = AcceptKeyword("else") ? ParseStatement() : null;
						return new MslIfStatement(condition, then, otherwise);
					}
				case "for":
					{
						Advance();
						Expect("(");
						MslStatement? initializer = null;
						if (!Accept(";"))
						{
							initializer = IsDeclarationStart() ? ParseDeclaration([]) : new MslExpressionStatement(ParseCommaExpression());
							Expect(";");
						}
						MslExpression? condition = Current.IsPunctuator(";") ? null : ParseExpression();
						Expect(";");
						MslExpression? increment = Current.IsPunctuator(")") ? null : ParseCommaExpression();
						Expect(")");
						return new MslForStatement(initializer, condition, increment, ParseStatement());
					}
				case "while":
					{
						Advance();
						Expect("(");
						MslExpression condition = ParseExpression();
						Expect(")");
						return new MslWhileStatement(condition, ParseStatement());
					}
				case "do":
					{
						Advance();
						MslStatement body = ParseStatement();
						if (!AcceptKeyword("while"))
						{
							throw Error("Expected 'while'");
						}
						Expect("(");
						MslExpression condition = ParseExpression();
						Expect(")");
						Expect(";");
						return new MslDoWhileStatement(body, condition);
					}
				case "switch":
					return ParseSwitch();
				case "break":
				case "continue":
					{
						string keyword = Advance().Text;
						Expect(";");
						return new MslJumpStatement(keyword);
					}
				case "return":
					{
						Advance();
						MslExpression? value = Current.IsPunctuator(";") ? null : ParseExpression();
						Expect(";");
						return new MslReturnStatement(value);
					}
			}
		}

		if (IsDeclarationStart())
		{
			MslDeclarationStatement declaration = ParseDeclaration([]);
			Expect(";");
			return declaration;
		}
		MslExpression expression = ParseCommaExpression();
		Expect(";");
		return new MslExpressionStatement(expression);
	}

	private MslSwitchStatement ParseSwitch()
	{
		Advance();
		Expect("(");
		MslExpression value = ParseExpression();
		Expect(")");
		Expect("{");
		List<MslSwitchSection> sections = [];
		while (!Accept("}"))
		{
			List<MslExpression?> labels = [];
			while (Current.IsIdentifier("case") || Current.IsIdentifier("default"))
			{
				if (AcceptKeyword("default"))
				{
					labels.Add(null);
				}
				else
				{
					Advance();
					labels.Add(ParseConditional());
				}
				Expect(":");
			}
			if (labels.Count == 0)
			{
				throw Error("Expected 'case' or 'default'");
			}
			List<MslStatement> statements = [];
			while (!Current.IsIdentifier("case") && !Current.IsIdentifier("default") && !Current.IsPunctuator("}"))
			{
				if (AtEnd)
				{
					throw Error("Unclosed switch");
				}
				statements.Add(ParseStatement());
			}
			sections.Add(new MslSwitchSection(labels, statements));
		}
		return new MslSwitchStatement(value, sections);
	}

	private bool IsDeclarationStart()
	{
		if (Current.Kind != MslTokenKind.Identifier)
		{
			return false;
		}
		if (StorageQualifiers.Contains(Current.Text) || AddressSpaces.Contains(Current.Text) || Current.Text is "const" or "struct")
		{
			return true;
		}
		int saved = position;
		try
		{
			return TryParseType(out MslTypeReference? type) && type is not null
				&& Current.Kind == MslTokenKind.Identifier && !StatementKeywords.Contains(Current.Text);
		}
		finally
		{
			position = saved;
		}
	}

	private MslExpression ParseCommaExpression()
	{
		MslExpression first = ParseExpression();
		if (!Current.IsPunctuator(","))
		{
			return first;
		}
		int tallest = height;
		List<MslExpression> expressions = [first];
		while (Accept(","))
		{
			expressions.Add(ParseExpression());
			tallest = Math.Max(tallest, height);
		}
		SetHeight(tallest + 1);
		return new MslCommaExpression(expressions);
	}

	/// <summary>
	/// Parses an expression without the comma operator.
	/// </summary>
	private MslExpression ParseExpression()
	{
		return ParseAssignment();
	}

	private MslExpression ParseAssignment()
	{
		Enter();
		MslExpression left = ParseConditional();
		if (Current.Kind == MslTokenKind.Punctuator && AssignmentOperators.Contains(Current.Text))
		{
			int leftHeight = height;
			string op = Advance().Text;
			MslExpression right = Current.IsPunctuator("{") ? ParseInitializerList() : ParseAssignment();
			SetHeight(Math.Max(leftHeight, height) + 1);
			left = new MslAssignmentExpression(op, left, right);
		}
		nesting--;
		return left;
	}

	private MslExpression ParseConditional()
	{
		MslExpression condition = ParseBinary(1);
		if (!Accept("?"))
		{
			return condition;
		}
		int tallest = height;
		MslExpression whenTrue = ParseAssignment();
		tallest = Math.Max(tallest, height);
		Expect(":");
		MslExpression whenFalse = ParseAssignment();
		SetHeight(Math.Max(tallest, height) + 1);
		return new MslConditionalExpression(condition, whenTrue, whenFalse);
	}

	private MslExpression ParseBinary(int minPrecedence)
	{
		MslExpression left = ParseUnary();
		while (Current.Kind == MslTokenKind.Punctuator && BinaryPrecedence.TryGetValue(Current.Text, out int precedence) && precedence >= minPrecedence)
		{
			int leftHeight = height;
			string op = Advance().Text;
			MslExpression right = ParseBinary(precedence + 1);
			SetHeight(Math.Max(leftHeight, height) + 1);
			left = new MslBinaryExpression(op, left, right);
		}
		return left;
	}

	private MslExpression ParseUnary()
	{
		if (Current.Kind == MslTokenKind.Punctuator)
		{
			switch (Current.Text)
			{
				case "+":
				case "-":
				case "!":
				case "~":
				case "++":
				case "--":
				case "*":
				case "&":
					{
						string op = Advance().Text;
						return new MslUnaryExpression(op, ParseNestedUnary(), false);
					}
				case "(":
					{
						int saved = position;
						Advance();
						if (TryParseType(out MslTypeReference? type, strict: true) && type is not null && Accept(")") && StartsOperand(Current))
						{
							return new MslCastExpression(type, ParseNestedUnary());
						}
						position = saved;
						break;
					}
			}
		}
		return ParsePostfix(ParsePrimary());
	}

	/// <summary>
	/// Parses the operand of a prefix operator or cast, one level deeper, and counts the operator in <see cref="height"/>.
	/// </summary>
	private MslExpression ParseNestedUnary()
	{
		Enter();
		MslExpression operand = ParseUnary();
		nesting--;
		SetHeight(height + 1);
		return operand;
	}

	private static bool StartsOperand(MslToken token)
	{
		return token.Kind is MslTokenKind.Identifier or MslTokenKind.Number
			|| (token.Kind == MslTokenKind.Punctuator && token.Text is "(" or "-" or "+" or "!" or "~" or "*" or "&" or "{");
	}

	/// <summary>
	/// Parses the postfix operators after <paramref name="expression"/>, whose height <see cref="height"/> holds.
	/// </summary>
	private MslExpression ParsePostfix(MslExpression expression)
	{
		int expressionHeight = height;
		while (true)
		{
			if (Accept("("))
			{
				List<MslExpression> arguments = ParseArguments();
				SetHeight(Math.Max(expressionHeight, height) + 1);
				expression = new MslCallExpression(expression, [], arguments);
			}
			else if (Current.IsPunctuator("[") && !Peek(1).IsPunctuator("["))
			{
				Advance();
				MslExpression index = ParseCommaExpression();
				Expect("]");
				SetHeight(Math.Max(expressionHeight, height) + 1);
				expression = new MslIndexExpression(expression, index);
			}
			else if (Accept("."))
			{
				SetHeight(expressionHeight + 1);
				expression = new MslMemberExpression(expression, ExpectIdentifier(), false);
			}
			else if (Accept("->"))
			{
				SetHeight(expressionHeight + 1);
				expression = new MslMemberExpression(expression, ExpectIdentifier(), true);
			}
			else if (Current.IsPunctuator("++") || Current.IsPunctuator("--"))
			{
				SetHeight(expressionHeight + 1);
				expression = new MslUnaryExpression(Advance().Text, expression, true);
			}
			else
			{
				height = expressionHeight;
				return expression;
			}
			expressionHeight = height;
		}
	}

	/// <summary>
	/// Parses an argument list after its opening parenthesis and sets <see cref="height"/> to the height of the tallest argument, or 0.
	/// </summary>
	private List<MslExpression> ParseArguments()
	{
		List<MslExpression> arguments = [];
		height = 0;
		if (Accept(")"))
		{
			return arguments;
		}
		int tallest = 0;
		do
		{
			arguments.Add(Current.IsPunctuator("{") ? ParseInitializerList() : ParseAssignment());
			tallest = Math.Max(tallest, height);
		}
		while (Accept(","));
		Expect(")");
		height = tallest;
		return arguments;
	}

	private MslExpression ParsePrimary()
	{
		MslToken token = Current;
		if (token.Kind == MslTokenKind.Number)
		{
			Advance();
			SetHeight(1);
			return new MslLiteralExpression(token.Text);
		}
		if (token.IsPunctuator("("))
		{
			Advance();
			MslExpression inner = ParseCommaExpression();
			Expect(")");
			return inner;
		}
		if (token.IsPunctuator("{"))
		{
			return ParseInitializerList();
		}
		if (token.Kind == MslTokenKind.Identifier)
		{
			Advance();
			SetHeight(1);
			if (token.Text is "true" or "false")
			{
				return new MslLiteralExpression(token.Text);
			}
			string name = token.Text;
			while (Current.IsPunctuator("::") && Peek(1).Kind == MslTokenKind.Identifier)
			{
				Advance();
				name += "::" + Advance().Text;
			}
			name = StripMetalNamespace(name);

			if (Current.IsPunctuator("<") && (TemplateFunctions.Contains(name) || name is "vec" or "matrix" or "array" or "spvUnsafeArray"))
			{
				List<MslTypeReference> arguments = [];
				if (!TryParseTemplateArguments(arguments))
				{
					throw Error($"Expected template arguments for {name}");
				}
				Expect("(");
				List<MslExpression> callArguments = ParseArguments();
				SetHeight(Math.Max(1, height) + 1);
				return new MslCallExpression(new MslIdentifierExpression(name), arguments, callArguments);
			}
			return new MslIdentifierExpression(name);
		}
		throw Error("Expected an expression");
	}

	private MslInitializerListExpression ParseInitializerList()
	{
		Expect("{");
		Enter();
		List<MslExpression> elements = [];
		int tallest = 0;
		while (!Accept("}"))
		{
			elements.Add(Current.IsPunctuator("{") ? ParseInitializerList() : ParseAssignment());
			tallest = Math.Max(tallest, height);
			if (!Accept(","))
			{
				Expect("}");
				break;
			}
		}
		nesting--;
		SetHeight(tallest + 1);
		return new MslInitializerListExpression(elements);
	}
}
