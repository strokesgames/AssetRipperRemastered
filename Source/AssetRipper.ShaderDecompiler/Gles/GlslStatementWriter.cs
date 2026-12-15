using System.Globalization;

namespace AssetRipper.ShaderDecompiler.Gles;

/// <summary>
/// Writes GLSL statements and local declarations as HLSL lines.
/// </summary>
/// <param name="context">The stage context.</param>
/// <param name="expressions">The expression translator.</param>
/// <param name="returnStatement">What a return in the entry function becomes, such as <c>return o;</c>.</param>
internal sealed class GlslStatementWriter(GlesTranslationContext context, GlslExpressionTranslator expressions, string returnStatement)
{
	/// <summary>
	/// Names the output reserves for its own variables; GLSL variables with these names get an underscore.
	/// </summary>
	private static readonly HashSet<string> ReservedNames = new(
	[
		GlesBuiltinVariables.VertexInput, GlesBuiltinVariables.Output, GlesBuiltinVariables.FragmentInput,
		GlesBuiltinVariables.FragCoordLocal, GlesBuiltinVariables.PointSizeLocal,
		"facing", "sampleindex", "primitiveid", "rendertargetarrayindex",
		"sample", "centroid", "linear", "point", "line", "triangle", "lineadj", "triangleadj", "vector", "matrix", "pass", "technique",
		"texture", "sampler", "string", "compile", "half", "double", "dword", "register", "packoffset", "static", "extern", "snorm",
		"unorm", "nointerpolation", "groupshared", "row_major", "column_major", "cbuffer", "tbuffer", "typedef", "asm", "precise",
	], StringComparer.Ordinal);

	/// <summary>
	/// The HLSL name for a GLSL variable or function name.
	/// </summary>
	public static string SafeName(string name)
	{
		return ReservedNames.Contains(name) ? $"{name}_" : name;
	}

	/// <summary>
	/// Writes the statements of a block at <paramref name="indent"/> (without braces). Returns whether the last statement returns.
	/// </summary>
	public bool WriteStatements(IReadOnlyList<GlslStatement> statements, List<string> lines, int indent)
	{
		bool returns = false;
		foreach (GlslStatement statement in statements)
		{
			WriteStatement(statement, lines, indent);
			returns = statement is GlslJumpStatement { Keyword: "return" };
		}
		return returns;
	}

	private void WriteStatement(GlslStatement statement, List<string> lines, int indent)
	{
		string tabs = new('\t', indent);
		switch (statement)
		{
			case GlslBlockStatement block:
				lines.Add($"{tabs}{{");
				context.PushScope();
				WriteStatements(block.Statements, lines, indent + 1);
				context.PopScope();
				lines.Add($"{tabs}}}");
				break;
			case GlslDeclarationStatement declaration:
				lines.Add($"{tabs}{TranslateDeclaration(declaration.Declaration, false)};");
				break;
			case GlslExpressionStatement expression:
				lines.Add($"{tabs}{expressions.Translate(expression.Expression).Text};");
				break;
			case GlslIfStatement conditional:
				WriteIf(conditional, lines, indent, string.Empty);
				break;
			case GlslForStatement loop:
				{
					context.PushScope();
					string initializer = loop.Initializer switch
					{
						null => string.Empty,
						GlslDeclarationStatement declaration => TranslateDeclaration(declaration.Declaration, false),
						GlslExpressionStatement expression => expressions.Translate(expression.Expression).Text,
						_ => throw new GlslTranslationException("Unsupported for loop initializer."),
					};
					string condition = loop.Condition is null ? string.Empty : expressions.Translate(loop.Condition).Text;
					string step = loop.Step is null ? string.Empty : expressions.Translate(loop.Step).Text;
					lines.Add($"{tabs}for ({initializer}; {condition}; {step})");
					WriteBody(loop.Body, lines, indent);
					context.PopScope();
				}
				break;
			case GlslWhileStatement loop:
				lines.Add($"{tabs}while ({expressions.Translate(loop.Condition).Text})");
				WriteBody(loop.Body, lines, indent);
				break;
			case GlslDoWhileStatement loop:
				lines.Add($"{tabs}do");
				WriteBody(loop.Body, lines, indent);
				lines.Add($"{tabs}while ({expressions.Translate(loop.Condition).Text});");
				break;
			case GlslSwitchStatement switchStatement:
				lines.Add($"{tabs}switch ({expressions.Translate(switchStatement.Selector).Text})");
				lines.Add($"{tabs}{{");
				context.PushScope();
				foreach (GlslStatement inner in switchStatement.Body)
				{
					if (inner is GlslCaseLabelStatement label)
					{
						lines.Add(label.Value is null
							? $"{tabs}\tdefault:"
							: $"{tabs}\tcase {expressions.Translate(label.Value).Text}:");
					}
					else
					{
						WriteStatement(inner, lines, indent + 2);
					}
				}
				context.PopScope();
				lines.Add($"{tabs}}}");
				break;
			case GlslCaseLabelStatement:
				throw new GlslTranslationException("A case label outside a switch.");
			case GlslJumpStatement jump:
				lines.Add($"{tabs}{TranslateJump(jump)}");
				break;
			case GlslEmptyStatement:
				break;
			default:
				throw new GlslTranslationException($"Unsupported statement {statement.GetType().Name}.");
		}
	}

	private void WriteIf(GlslIfStatement conditional, List<string> lines, int indent, string prefix)
	{
		string tabs = new('\t', indent);
		lines.Add($"{tabs}{prefix}if ({expressions.Translate(conditional.Condition).Text})");
		WriteBody(conditional.Then, lines, indent);
		if (conditional.Else is GlslIfStatement elseIf)
		{
			WriteIf(elseIf, lines, indent, "else ");
		}
		else if (conditional.Else is not null)
		{
			lines.Add($"{tabs}else");
			WriteBody(conditional.Else, lines, indent);
		}
	}

	/// <summary>
	/// Writes the body of a control statement, always in braces.
	/// </summary>
	private void WriteBody(GlslStatement body, List<string> lines, int indent)
	{
		string tabs = new('\t', indent);
		lines.Add($"{tabs}{{");
		context.PushScope();
		if (body is GlslBlockStatement block)
		{
			WriteStatements(block.Statements, lines, indent + 1);
		}
		else
		{
			WriteStatement(body, lines, indent + 1);
		}
		context.PopScope();
		lines.Add($"{tabs}}}");
	}

	private string TranslateJump(GlslJumpStatement jump)
	{
		if (jump.Keyword != "return")
		{
			return $"{jump.Keyword};";
		}
		if (context.CurrentFunction == "main")
		{
			return returnStatement;
		}
		return jump.Value is null ? "return;" : $"return {expressions.Translate(jump.Value).Text};";
	}

	/// <summary>
	/// Translates a local declaration without the semicolon, and declares its names in the current scope.
	/// </summary>
	/// <param name="declaration">The declaration.</param>
	/// <param name="isStatic">Whether to write a static (global) declaration.</param>
	/// <param name="hlslName">Maps a declared GLSL name to its HLSL name; null uses <see cref="SafeName"/>.</param>
	/// <param name="declareGlobal">Whether the symbols go to the globals instead of the current scope.</param>
	public string TranslateDeclaration(GlslVariableDeclaration declaration, bool isStatic, Func<string, string>? hlslName = null, bool declareGlobal = false)
	{
		GlslType baseType = context.ResolveType(declaration.Type.Name);
		List<string> parts = [];
		foreach (GlslDeclarator declarator in declaration.Declarators)
		{
			GlslType type = ResolveDeclaratorType(baseType, declaration.Type, declarator);
			string name = hlslName is null ? SafeName(declarator.Name) : hlslName(declarator.Name);
			string suffix = type.IsArray ? string.Create(CultureInfo.InvariantCulture, $"[{type.ArrayLength}]") : string.Empty;
			string text = $"{name}{suffix}";
			if (declarator.Initializer is not null)
			{
				text += $" = {TranslateInitializer(declarator.Initializer, type)}";
			}
			parts.Add(text);
			GlslSymbol symbol = new(declarator.Name, type, name, HlslPrecedence.Primary);
			if (declareGlobal)
			{
				context.Globals[declarator.Name] = symbol;
			}
			else
			{
				context.DeclareLocal(symbol);
			}
		}
		string qualifier = (isStatic, declaration.Qualifiers.Storage == "const") switch
		{
			(true, true) => "static const ",
			(true, false) => "static ",
			(false, true) => "const ",
			_ => string.Empty,
		};
		return $"{qualifier}{baseType.ToHlsl()} {string.Join(", ", parts)}";
	}

	/// <summary>
	/// The type of one declared name: the base type, with the array size from the type or the declarator.
	/// </summary>
	public GlslType ResolveDeclaratorType(GlslType baseType, GlslTypeSpecifier specifier, GlslDeclarator declarator)
	{
		if (!specifier.IsArray && !declarator.IsArray)
		{
			return baseType;
		}
		if (specifier.IsArray && declarator.IsArray)
		{
			throw new GlslTranslationException("Arrays of arrays are not supported.");
		}
		GlslExpression? size = specifier.IsArray ? specifier.ArraySize : declarator.ArraySize;
		if (size is null)
		{
			if (declarator.Initializer is GlslCallExpression { IsArrayConstructor: true } constructor)
			{
				return baseType.WithArray(constructor.Arguments.Count);
			}
			throw new GlslTranslationException($"The array {declarator.Name} has no size.");
		}
		return baseType.WithArray(EvaluateSize(size, declarator.Name));
	}

	/// <summary>
	/// Evaluates an array size: a constant expression, or a global integer constant.
	/// </summary>
	public int EvaluateSize(GlslExpression size, string name)
	{
		if (GlslExpressionTranslator.TryEvaluateConstant(size, out long value) && value is > 0 and <= int.MaxValue)
		{
			return (int)value;
		}
		throw new GlslTranslationException($"The size of the array {name} is not a constant.");
	}

	private string TranslateInitializer(GlslExpression initializer, GlslType type)
	{
		if (initializer is GlslCallExpression { IsArrayConstructor: true } array)
		{
			GlslType element = type.Element;
			List<string> values = [];
			foreach (GlslExpression argument in array.Arguments)
			{
				values.Add(TranslateInitializer(argument, element));
			}
			return $"{{ {string.Join(", ", values)} }}";
		}
		if (initializer is GlslCallExpression call && type.Base == GlslBaseType.Struct && string.Equals(call.Callee, type.Name, StringComparison.Ordinal))
		{
			GlslStructInfo info = context.Structs[call.Callee];
			List<string> values = [];
			for (int i = 0; i < call.Arguments.Count && i < info.Members.Count; i++)
			{
				values.Add(TranslateInitializer(call.Arguments[i], info.Members[i].Type));
			}
			return $"{{ {string.Join(", ", values)} }}";
		}
		return expressions.Translate(initializer).At(HlslPrecedence.Assignment);
	}
}
