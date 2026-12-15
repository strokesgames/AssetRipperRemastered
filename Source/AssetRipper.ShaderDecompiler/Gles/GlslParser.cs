namespace AssetRipper.ShaderDecompiler.Gles;

/// <summary>
/// A recursive descent parser for preprocessed GLSL (ES 1.00 to 3.20 and desktop GLSL as Unity's compilers emit it).
/// </summary>
/// <remarks>
/// Nesting is limited to <see cref="MaxDepth"/> levels: statements and parenthesized or nested expressions while parsing, and the
/// height of every expression tree, which also grows with chains such as <c>a + b + c</c>. Unity's compilers nest far less. The
/// limit turns a malformed program into a translation error instead of a stack overflow, here and in the translation, which
/// recurses over the same trees.
/// </remarks>
internal sealed class GlslParser
{
	/// <summary>
	/// The deepest nesting of statements and expressions, and the tallest expression tree, the parser accepts.
	/// </summary>
	public const int MaxDepth = 128;

	private static readonly string[][] BinaryLevels =
	[
		["||"],
		["^^"],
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

	private static readonly HashSet<string> AssignmentOperators = new(["=", "+=", "-=", "*=", "/=", "%=", "<<=", ">>=", "&=", "|=", "^="], StringComparer.Ordinal);

	private static readonly HashSet<string> StorageQualifiers = new(["const", "uniform", "in", "out", "inout", "attribute", "varying", "buffer", "shared"], StringComparer.Ordinal);

	private static readonly HashSet<string> IgnoredQualifiers = new(["highp", "mediump", "lowp", "invariant", "precise", "readonly", "writeonly", "coherent", "volatile", "restrict", "patch"], StringComparer.Ordinal);

	private readonly List<GlslToken> tokens;
	private readonly HashSet<string> structNames = new(StringComparer.Ordinal);
	private int position;
	private int depth;

	/// <summary>
	/// The height of the tree the last expression method returned: 1 for a leaf, one more than the tallest operand otherwise.
	/// </summary>
	private int height;

	private GlslParser(List<GlslToken> tokens)
	{
		this.tokens = tokens;
	}

	private GlslToken Current => tokens[position];

	/// <summary>
	/// Parses preprocessed GLSL.
	/// </summary>
	/// <exception cref="GlslTranslationException">The source is not valid GLSL or uses syntax the parser does not support.</exception>
	public static GlslTranslationUnit Parse(string source)
	{
		GlslParser parser = new(GlslLexer.Tokenize(source));
		List<GlslExternalDeclaration> declarations = [];
		while (parser.Current.Kind != GlslTokenKind.End)
		{
			parser.ParseExternal(declarations);
		}
		return new GlslTranslationUnit(declarations);
	}

	/// <summary>
	/// Parses a single expression, for tests and diagnostics.
	/// </summary>
	public static GlslExpression ParseExpression(string source)
	{
		GlslParser parser = new(GlslLexer.Tokenize(source));
		GlslExpression expression = parser.ParseExpression();
		if (parser.Current.Kind != GlslTokenKind.End)
		{
			throw parser.Error("end of expression");
		}
		return expression;
	}

	private GlslToken Peek(int offset)
	{
		int index = Math.Min(position + offset, tokens.Count - 1);
		return tokens[index];
	}

	private GlslToken Next()
	{
		GlslToken token = Current;
		if (position < tokens.Count - 1)
		{
			position++;
		}
		return token;
	}

	private bool Accept(string text)
	{
		if (Current.Is(text))
		{
			Next();
			return true;
		}
		return false;
	}

	private void Expect(string text)
	{
		if (!Accept(text))
		{
			throw Error($"'{text}'");
		}
	}

	private string ExpectIdentifier()
	{
		if (Current.Kind != GlslTokenKind.Identifier)
		{
			throw Error("an identifier");
		}
		return Next().Text;
	}

	private GlslTranslationException Error(string expected)
	{
		string found = Current.Kind == GlslTokenKind.End ? "the end of the source" : $"'{Current.Text}'";
		return new GlslTranslationException($"Expected {expected} but found {found} on line {Current.Line}.");
	}

	private bool IsTypeName(GlslToken token)
	{
		return token.Kind == GlslTokenKind.Identifier && (GlslType.IsBuiltinTypeName(token.Text) || structNames.Contains(token.Text));
	}

	/// <summary>
	/// Enters one level of nesting; the caller decrements <see cref="depth"/> when it leaves.
	/// </summary>
	private void Enter()
	{
		depth++;
		if (depth > MaxDepth)
		{
			throw TooDeep();
		}
	}

	/// <summary>
	/// Records the height of the expression being returned.
	/// </summary>
	private void SetHeight(int value)
	{
		if (value > MaxDepth)
		{
			throw TooDeep();
		}
		height = value;
	}

	private GlslTranslationException TooDeep()
	{
		return new GlslTranslationException($"The program nests statements or expressions more than {MaxDepth} levels deep on line {Current.Line}.");
	}

	private void ParseExternal(List<GlslExternalDeclaration> declarations)
	{
		if (Accept(";"))
		{
			return;
		}
		if (Current.Is("precision"))
		{
			SkipPast(";");
			return;
		}

		GlslQualifiers qualifiers = ParseQualifiers();
		if (Accept(";"))
		{
			declarations.Add(new GlslQualifierDeclaration(qualifiers));
			return;
		}

		if (Current.Is("struct"))
		{
			GlslStructDefinition definition = ParseStruct();
			declarations.Add(definition);
			if (!Accept(";"))
			{
				declarations.Add(ParseDeclarators(qualifiers, new GlslTypeSpecifier(definition.Name, false, null), ExpectIdentifier()));
			}
			return;
		}

		if (Current.Kind == GlslTokenKind.Identifier && Peek(1).Is("{") && qualifiers.Storage is "uniform" or "buffer" or "in" or "out")
		{
			declarations.Add(ParseBlock(qualifiers));
			return;
		}

		GlslTypeSpecifier type = ParseTypeSpecifier();
		string name = ExpectIdentifier();
		if (Current.Is("("))
		{
			declarations.Add(ParseFunction(type, name));
			return;
		}
		declarations.Add(ParseDeclarators(qualifiers, type, name));
	}

	private void SkipPast(string text)
	{
		while (Current.Kind != GlslTokenKind.End && !Current.Is(text))
		{
			Next();
		}
		Expect(text);
	}

	private GlslQualifiers ParseQualifiers()
	{
		string storage = string.Empty;
		string interpolation = string.Empty;
		bool centroid = false;
		bool readOnly = false;
		bool coherent = false;
		List<GlslLayoutQualifier> layout = [];
		while (Current.Kind == GlslTokenKind.Identifier)
		{
			string word = Current.Text;
			if (word == "layout")
			{
				Next();
				Expect("(");
				while (!Accept(")"))
				{
					string layoutName = ExpectIdentifier();
					string? value = null;
					if (Accept("="))
					{
						value = Next().Text;
					}
					layout.Add(new GlslLayoutQualifier(layoutName, value));
					Accept(",");
				}
			}
			else if (StorageQualifiers.Contains(word))
			{
				Next();
				// "const in" on parameters and "centroid in" keep the storage word that matters.
				storage = storage == "const" && word == "in" ? storage : word;
			}
			else if (word is "flat" or "smooth" or "noperspective")
			{
				Next();
				interpolation = word;
			}
			else if (word is "centroid" or "sample")
			{
				Next();
				centroid = true;
			}
			else if (word is "readonly" or "coherent")
			{
				Next();
				readOnly |= word == "readonly";
				coherent |= word == "coherent";
			}
			else if (IgnoredQualifiers.Contains(word))
			{
				Next();
			}
			else
			{
				break;
			}
		}
		return new GlslQualifiers(storage, interpolation, centroid, layout, readOnly, coherent);
	}

	private GlslTypeSpecifier ParseTypeSpecifier()
	{
		if (Current.Kind != GlslTokenKind.Identifier)
		{
			throw Error("a type");
		}
		string name = Next().Text;
		if (Accept("["))
		{
			GlslExpression? size = Current.Is("]") ? null : ParseExpression();
			Expect("]");
			return new GlslTypeSpecifier(name, true, size);
		}
		return new GlslTypeSpecifier(name, false, null);
	}

	private GlslStructDefinition ParseStruct()
	{
		Expect("struct");
		string name = ExpectIdentifier();
		structNames.Add(name);
		Expect("{");
		List<GlslVariableDeclaration> members = ParseMembers();
		return new GlslStructDefinition(name, members);
	}

	private List<GlslVariableDeclaration> ParseMembers()
	{
		List<GlslVariableDeclaration> members = [];
		while (!Accept("}"))
		{
			GlslQualifiers qualifiers = ParseQualifiers();
			GlslTypeSpecifier type = ParseTypeSpecifier();
			members.Add(ParseDeclarators(qualifiers, type, ExpectIdentifier()));
		}
		return members;
	}

	private GlslBlockDefinition ParseBlock(GlslQualifiers qualifiers)
	{
		string blockName = ExpectIdentifier();
		Expect("{");
		List<GlslVariableDeclaration> members = ParseMembers();
		string? instance = null;
		bool isArray = false;
		if (Current.Kind == GlslTokenKind.Identifier)
		{
			instance = Next().Text;
			if (Accept("["))
			{
				isArray = true;
				if (!Current.Is("]"))
				{
					ParseExpression();
				}
				Expect("]");
			}
		}
		Expect(";");
		return new GlslBlockDefinition(qualifiers, blockName, members, instance, isArray);
	}

	private GlslVariableDeclaration ParseDeclarators(GlslQualifiers qualifiers, GlslTypeSpecifier type, string firstName)
	{
		List<GlslDeclarator> declarators = [];
		string name = firstName;
		while (true)
		{
			bool isArray = false;
			GlslExpression? size = null;
			if (Accept("["))
			{
				isArray = true;
				if (!Current.Is("]"))
				{
					size = ParseExpression();
				}
				Expect("]");
			}
			GlslExpression? initializer = null;
			if (Accept("="))
			{
				initializer = ParseAssignment();
			}
			declarators.Add(new GlslDeclarator(name, isArray, size, initializer));
			if (!Accept(","))
			{
				break;
			}
			name = ExpectIdentifier();
		}
		Expect(";");
		return new GlslVariableDeclaration(qualifiers, type, declarators);
	}

	private GlslFunctionDefinition ParseFunction(GlslTypeSpecifier returnType, string name)
	{
		Expect("(");
		List<GlslParameter> parameters = [];
		if (Current.Is("void") && Peek(1).Is(")"))
		{
			Next();
		}
		while (!Accept(")"))
		{
			GlslQualifiers qualifiers = ParseQualifiers();
			GlslTypeSpecifier type = ParseTypeSpecifier();
			string parameterName = Current.Kind == GlslTokenKind.Identifier ? Next().Text : string.Empty;
			bool isArray = false;
			GlslExpression? size = null;
			if (Accept("["))
			{
				isArray = true;
				if (!Current.Is("]"))
				{
					size = ParseExpression();
				}
				Expect("]");
			}
			parameters.Add(new GlslParameter(qualifiers.Storage == "const" ? "in" : qualifiers.Storage, type, parameterName, isArray, size));
			Accept(",");
		}
		if (Accept(";"))
		{
			return new GlslFunctionDefinition(returnType, name, parameters, null);
		}
		return new GlslFunctionDefinition(returnType, name, parameters, ParseBlockStatement());
	}

	private GlslBlockStatement ParseBlockStatement()
	{
		Expect("{");
		List<GlslStatement> statements = [];
		while (!Accept("}"))
		{
			if (Current.Kind == GlslTokenKind.End)
			{
				throw Error("'}'");
			}
			statements.Add(ParseStatement());
		}
		return new GlslBlockStatement(statements);
	}

	private GlslStatement ParseStatement()
	{
		Enter();
		GlslStatement statement = ParseNestedStatement();
		depth--;
		return statement;
	}

	private GlslStatement ParseNestedStatement()
	{
		if (Current.Is("{"))
		{
			return ParseBlockStatement();
		}
		if (Accept(";"))
		{
			return new GlslEmptyStatement();
		}
		if (Current.Kind == GlslTokenKind.Identifier)
		{
			switch (Current.Text)
			{
				case "if":
					{
						Next();
						Expect("(");
						GlslExpression condition = ParseExpression();
						Expect(")");
						GlslStatement then = ParseStatement();
						GlslStatement? otherwise = Accept("else") ? ParseStatement() : null;
						return new GlslIfStatement(condition, then, otherwise);
					}
				case "for":
					{
						Next();
						Expect("(");
						GlslStatement? initializer = Accept(";") ? null : ParseSimpleStatement();
						GlslExpression? condition = Current.Is(";") ? null : ParseExpression();
						Expect(";");
						GlslExpression? step = Current.Is(")") ? null : ParseExpression();
						Expect(")");
						return new GlslForStatement(initializer, condition, step, ParseStatement());
					}
				case "while":
					{
						Next();
						Expect("(");
						GlslExpression condition = ParseExpression();
						Expect(")");
						return new GlslWhileStatement(condition, ParseStatement());
					}
				case "do":
					{
						Next();
						GlslStatement body = ParseStatement();
						Expect("while");
						Expect("(");
						GlslExpression condition = ParseExpression();
						Expect(")");
						Expect(";");
						return new GlslDoWhileStatement(body, condition);
					}
				case "switch":
					{
						Next();
						Expect("(");
						GlslExpression selector = ParseExpression();
						Expect(")");
						GlslBlockStatement body = ParseBlockStatement();
						return new GlslSwitchStatement(selector, body.Statements);
					}
				case "case":
					{
						Next();
						GlslExpression value = ParseExpression();
						Expect(":");
						return new GlslCaseLabelStatement(value);
					}
				case "default":
					Next();
					Expect(":");
					return new GlslCaseLabelStatement(null);
				case "break":
				case "continue":
				case "discard":
					{
						string keyword = Next().Text;
						Expect(";");
						return new GlslJumpStatement(keyword, null);
					}
				case "return":
					{
						Next();
						GlslExpression? value = Current.Is(";") ? null : ParseExpression();
						Expect(";");
						return new GlslJumpStatement("return", value);
					}
				case "precision":
					SkipPast(";");
					return new GlslEmptyStatement();
			}
		}
		return ParseSimpleStatement();
	}

	/// <summary>
	/// Parses a declaration or an expression statement, including its semicolon.
	/// </summary>
	private GlslStatement ParseSimpleStatement()
	{
		if (IsDeclarationStart())
		{
			GlslQualifiers qualifiers = ParseQualifiers();
			GlslTypeSpecifier type = ParseTypeSpecifier();
			return new GlslDeclarationStatement(ParseDeclarators(qualifiers, type, ExpectIdentifier()));
		}
		GlslExpression expression = ParseExpression();
		Expect(";");
		return new GlslExpressionStatement(expression);
	}

	private bool IsDeclarationStart()
	{
		GlslToken token = Current;
		if (token.Kind != GlslTokenKind.Identifier)
		{
			return false;
		}
		if (StorageQualifiers.Contains(token.Text) || IgnoredQualifiers.Contains(token.Text) || token.Text is "layout" or "flat" or "smooth" or "noperspective" or "centroid")
		{
			return true;
		}
		if (!IsTypeName(token))
		{
			return false;
		}
		GlslToken next = Peek(1);
		if (next.Kind == GlslTokenKind.Identifier)
		{
			return true;
		}
		if (next.Is("["))
		{
			// "vec4[2] a" declares, "vec4[2](...)" constructs: find the token after the closing bracket.
			int offset = 2;
			while (!Peek(offset).Is("]") && Peek(offset).Kind != GlslTokenKind.End)
			{
				offset++;
			}
			return Peek(offset + 1).Kind == GlslTokenKind.Identifier;
		}
		return false;
	}

	private GlslExpression ParseExpression()
	{
		GlslExpression first = ParseAssignment();
		if (!Current.Is(","))
		{
			return first;
		}
		int tallest = height;
		List<GlslExpression> expressions = [first];
		while (Accept(","))
		{
			expressions.Add(ParseAssignment());
			tallest = Math.Max(tallest, height);
		}
		SetHeight(tallest + 1);
		return new GlslSequenceExpression(expressions);
	}

	private GlslExpression ParseAssignment()
	{
		Enter();
		GlslExpression left = ParseConditional();
		if (Current.Kind == GlslTokenKind.Punctuator && AssignmentOperators.Contains(Current.Text))
		{
			int leftHeight = height;
			string op = Next().Text;
			GlslExpression value = ParseAssignment();
			SetHeight(Math.Max(leftHeight, height) + 1);
			left = new GlslAssignmentExpression(op, left, value);
		}
		depth--;
		return left;
	}

	private GlslExpression ParseConditional()
	{
		GlslExpression condition = ParseBinary(0);
		if (Accept("?"))
		{
			int tallest = height;
			GlslExpression whenTrue = ParseExpression();
			tallest = Math.Max(tallest, height);
			Expect(":");
			GlslExpression whenFalse = ParseAssignment();
			SetHeight(Math.Max(tallest, height) + 1);
			return new GlslConditionalExpression(condition, whenTrue, whenFalse);
		}
		return condition;
	}

	private GlslExpression ParseBinary(int level)
	{
		if (level == BinaryLevels.Length)
		{
			return ParseUnary();
		}
		GlslExpression left = ParseBinary(level + 1);
		while (Current.Kind == GlslTokenKind.Punctuator && BinaryLevels[level].Contains(Current.Text, StringComparer.Ordinal))
		{
			int leftHeight = height;
			string op = Next().Text;
			GlslExpression right = ParseBinary(level + 1);
			SetHeight(Math.Max(leftHeight, height) + 1);
			left = new GlslBinaryExpression(op, left, right);
		}
		return left;
	}

	private GlslExpression ParseUnary()
	{
		if (Current.Kind == GlslTokenKind.Punctuator && Current.Text is "+" or "-" or "!" or "~" or "++" or "--")
		{
			string op = Next().Text;
			Enter();
			GlslExpression operand = ParseUnary();
			depth--;
			SetHeight(height + 1);
			return new GlslUnaryExpression(op, operand, false);
		}
		return ParsePostfix();
	}

	private GlslExpression ParsePostfix()
	{
		GlslExpression expression = ParsePrimary();
		int expressionHeight = height;
		while (true)
		{
			if (Accept("["))
			{
				GlslExpression index = ParseExpression();
				Expect("]");
				SetHeight(Math.Max(expressionHeight, height) + 1);
				expression = new GlslIndexExpression(expression, index);
			}
			else if (Accept("."))
			{
				string member = ExpectIdentifier();
				SetHeight(expressionHeight + 1);
				if (Current.Is("("))
				{
					Next();
					Expect(")");
					expression = new GlslCallExpression($".{member}", [expression], null, false);
				}
				else
				{
					expression = new GlslMemberExpression(expression, member);
				}
			}
			else if (Current.Is("++") || Current.Is("--"))
			{
				SetHeight(expressionHeight + 1);
				expression = new GlslUnaryExpression(Next().Text, expression, true);
			}
			else
			{
				height = expressionHeight;
				return expression;
			}
			expressionHeight = height;
		}
	}

	private GlslExpression ParsePrimary()
	{
		GlslToken token = Current;
		switch (token.Kind)
		{
			case GlslTokenKind.IntLiteral:
				Next();
				SetHeight(1);
				return new GlslLiteralExpression(token.Text, token.Text.EndsWith('u') || token.Text.EndsWith('U') ? GlslType.UInt : GlslType.Int);
			case GlslTokenKind.FloatLiteral:
				Next();
				SetHeight(1);
				return new GlslLiteralExpression(token.Text, GlslType.Float);
			case GlslTokenKind.Punctuator when token.Text == "(":
				{
					Next();
					GlslExpression inner = ParseExpression();
					Expect(")");
					return inner;
				}
			case GlslTokenKind.Identifier:
				{
					Next();
					if (token.Text is "true" or "false")
					{
						SetHeight(1);
						return new GlslLiteralExpression(token.Text, GlslType.Bool);
					}
					if (Current.Is("("))
					{
						List<GlslExpression> arguments = ParseArguments();
						SetHeight(height + 1);
						return new GlslCallExpression(token.Text, arguments, null, false);
					}
					if (Current.Is("[") && IsTypeName(token))
					{
						Next();
						GlslExpression? size = null;
						int sizeHeight = 0;
						if (!Current.Is("]"))
						{
							size = ParseExpression();
							sizeHeight = height;
						}
						Expect("]");
						List<GlslExpression> elements = ParseArguments();
						SetHeight(Math.Max(sizeHeight, height) + 1);
						return new GlslCallExpression(token.Text, elements, size, true);
					}
					SetHeight(1);
					return new GlslIdentifierExpression(token.Text);
				}
		}
		throw Error("an expression");
	}

	/// <summary>
	/// Parses a parenthesized argument list and sets <see cref="height"/> to the height of the tallest argument, or 0.
	/// </summary>
	private List<GlslExpression> ParseArguments()
	{
		Expect("(");
		List<GlslExpression> arguments = [];
		int tallest = 0;
		if (Current.Is("void") && Peek(1).Is(")"))
		{
			Next();
		}
		while (!Accept(")"))
		{
			arguments.Add(ParseAssignment());
			tallest = Math.Max(tallest, height);
			if (!Current.Is(")"))
			{
				Expect(",");
			}
		}
		height = tallest;
		return arguments;
	}
}
