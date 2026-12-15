using AssetRipper.ShaderDecompiler.Metal.Syntax;
using System.Globalization;

namespace AssetRipper.ShaderDecompiler.Metal;

/// <summary>
/// Translates MSL statements to HLSL lines, with Allman braces and tab indentation.
/// </summary>
/// <remarks>
/// Conditions on function constants are evaluated (see <see cref="MslConstantFolder"/>) and only the taken branch is kept,
/// which removes the Metal-only code paths such as variable rasterization rate maps. <c>constexpr</c> samplers become
/// declared sampler states (see <see cref="MslSamplerNames"/>).
/// </remarks>
/// <param name="context">The stage context.</param>
/// <param name="returnType">The return type of the function being translated.</param>
internal sealed class MslStatementTranslator(MslStageContext context, MslType returnType)
{
	private readonly MslExpressionTranslator expressions = new(context);

	/// <summary>
	/// The expression translator this statement translator uses.
	/// </summary>
	public MslExpressionTranslator Expressions => expressions;

	/// <summary>
	/// Translates a block, including its braces, at indentation 0.
	/// </summary>
	public List<string> TranslateBlock(MslBlockStatement block)
	{
		List<string> lines = [];
		TranslateBraced(block, lines, 0);
		return lines;
	}

	/// <summary>
	/// Translates statements at the indentation <paramref name="indent"/> into <paramref name="output"/>.
	/// </summary>
	public void TranslateStatements(IEnumerable<MslStatement> statements, List<string> output, int indent)
	{
		foreach (MslStatement statement in statements)
		{
			TranslateStatement(statement, output, indent);
		}
	}

	private static string Indent(int indent)
	{
		return new('\t', indent);
	}

	/// <summary>
	/// Whether <paramref name="statements"/> contain an if statement on a known condition whose untaken branch has code.
	/// </summary>
	public static bool RemovesBranches(IEnumerable<MslStatement> statements, MslConstantFolder constants)
	{
		foreach (MslStatement statement in statements)
		{
			switch (statement)
			{
				case MslIfStatement ifStatement:
					if (constants.TryEvaluate(ifStatement.Condition) is { } condition)
					{
						MslStatement? dropped = condition.IsTrue ? ifStatement.Else : ifStatement.Then;
						if (dropped is not null && dropped is not MslBlockStatement { Statements.Count: 0 })
						{
							return true;
						}
					}
					if (RemovesBranches([ifStatement.Then], constants) || (ifStatement.Else is not null && RemovesBranches([ifStatement.Else], constants)))
					{
						return true;
					}
					break;
				case MslBlockStatement block when RemovesBranches(block.Statements, constants):
				case MslWhileStatement whileStatement when RemovesBranches([whileStatement.Body], constants):
				case MslDoWhileStatement doWhile when RemovesBranches([doWhile.Body], constants):
				case MslForStatement forStatement when RemovesBranches([forStatement.Body], constants):
					return true;
				case MslSwitchStatement switchStatement when switchStatement.Sections.Any(s => RemovesBranches(s.Statements, constants)):
					return true;
			}
		}
		return false;
	}

	private void TranslateBraced(MslStatement statement, List<string> output, int indent)
	{
		output.Add(Indent(indent) + "{");
		context.PushScope();
		if (statement is MslBlockStatement block)
		{
			TranslateStatements(block.Statements, output, indent + 1);
		}
		else
		{
			TranslateStatement(statement, output, indent + 1);
		}
		context.PopScope();
		output.Add(Indent(indent) + "}");
	}

	private void TranslateStatement(MslStatement statement, List<string> output, int indent)
	{
		context.EnterNesting();
		TranslateNestedStatement(statement, output, indent);
		context.LeaveNesting();
	}

	private void TranslateNestedStatement(MslStatement statement, List<string> output, int indent)
	{
		string prefix = Indent(indent);
		switch (statement)
		{
			case MslBlockStatement:
				TranslateBraced(statement, output, indent);
				break;
			case MslDeclarationStatement declaration:
				foreach (string line in TranslateDeclaration(declaration))
				{
					output.Add(prefix + line);
				}
				break;
			case MslExpressionStatement { Expression: MslCallExpression { FunctionName: "discard_fragment" } }:
				output.Add(prefix + "discard;");
				break;
			case MslExpressionStatement expressionStatement:
				output.Add(prefix + expressions.Translate(expressionStatement.Expression).Text + ";");
				break;
			case MslIfStatement ifStatement:
				TranslateIf(ifStatement, output, indent, prefix);
				break;
			case MslWhileStatement whileStatement:
				output.Add($"{prefix}while ({expressions.Translate(whileStatement.Condition).Text})");
				TranslateBraced(whileStatement.Body, output, indent);
				break;
			case MslDoWhileStatement doWhile:
				output.Add(prefix + "do");
				TranslateBraced(doWhile.Body, output, indent);
				output.Add($"{prefix}while ({expressions.Translate(doWhile.Condition).Text});");
				break;
			case MslForStatement forStatement:
				TranslateFor(forStatement, output, indent, prefix);
				break;
			case MslSwitchStatement switchStatement:
				TranslateSwitch(switchStatement, output, indent, prefix);
				break;
			case MslJumpStatement { Keyword.Length: 0 }:
				break;
			case MslJumpStatement jump:
				output.Add($"{prefix}{jump.Keyword};");
				break;
			case MslReturnStatement { Value: null }:
				output.Add(prefix + "return;");
				break;
			case MslReturnStatement returnStatement:
				output.Add($"{prefix}return {expressions.Translate(returnStatement.Value, returnType).Text};");
				break;
			default:
				context.ReportUnsupported(statement.GetType().Name);
				break;
		}
	}

	private void TranslateIf(MslIfStatement ifStatement, List<string> output, int indent, string prefix)
	{
		if (context.Constants.TryEvaluate(ifStatement.Condition) is { } condition)
		{
			// A condition on function constants: keep only the branch Direct3D takes.
			MslStatement? taken = condition.IsTrue ? ifStatement.Then : ifStatement.Else;
			if (taken is MslBlockStatement block && !block.Statements.Any(s => s is MslDeclarationStatement))
			{
				TranslateStatements(block.Statements, output, indent);
			}
			else if (taken is not null)
			{
				TranslateStatement(taken, output, indent);
			}
			return;
		}

		output.Add($"{prefix}if ({expressions.Translate(ifStatement.Condition).Text})");
		TranslateBraced(ifStatement.Then, output, indent);
		MslStatement? otherwise = ifStatement.Else;
		while (otherwise is MslIfStatement elseIf && context.Constants.TryEvaluate(elseIf.Condition) is null)
		{
			output.Add($"{prefix}else if ({expressions.Translate(elseIf.Condition).Text})");
			TranslateBraced(elseIf.Then, output, indent);
			otherwise = elseIf.Else;
		}
		if (otherwise is not null)
		{
			output.Add(prefix + "else");
			TranslateBraced(otherwise, output, indent);
		}
	}

	private void TranslateFor(MslForStatement forStatement, List<string> output, int indent, string prefix)
	{
		context.PushScope();
		string initializer = forStatement.Initializer switch
		{
			null => string.Empty,
			MslDeclarationStatement declaration => string.Join(" ", TranslateDeclaration(declaration)).TrimEnd(';'),
			MslExpressionStatement expression => expressions.Translate(expression.Expression).Text,
			_ => string.Empty,
		};
		string condition = forStatement.Condition is null ? string.Empty : expressions.Translate(forStatement.Condition).Text;
		string increment = forStatement.Increment is null ? string.Empty : expressions.Translate(forStatement.Increment).Text;
		output.Add($"{prefix}for ({initializer}; {condition}; {increment})");
		TranslateBraced(forStatement.Body, output, indent);
		context.PopScope();
	}

	private void TranslateSwitch(MslSwitchStatement switchStatement, List<string> output, int indent, string prefix)
	{
		output.Add($"{prefix}switch ({expressions.Translate(switchStatement.Value).Text})");
		output.Add(prefix + "{");
		context.PushScope();
		foreach (MslSwitchSection section in switchStatement.Sections)
		{
			foreach (MslExpression? label in section.Labels)
			{
				output.Add(label is null ? $"{prefix}\tdefault:" : $"{prefix}\tcase {expressions.Translate(label).Text}:");
			}
			TranslateStatements(section.Statements, output, indent + 2);
		}
		context.PopScope();
		output.Add(prefix + "}");
	}

	/// <summary>
	/// Translates a local declaration into one line per declarator, or none for a <c>constexpr</c> sampler.
	/// </summary>
	public List<string> TranslateDeclaration(MslDeclarationStatement declaration)
	{
		List<string> lines = [];
		bool isStatic = declaration.Qualifiers.Contains("constexpr", StringComparer.Ordinal) || declaration.Qualifiers.Contains("static", StringComparer.Ordinal);
		foreach (MslDeclarator declarator in declaration.Declarators)
		{
			MslType type = context.GetDeclaredType(declaration.Type, declarator);
			if (type.Kind == MslTypeKind.Sampler)
			{
				if (declarator.Initializer is MslCallExpression samplerArguments)
				{
					string name = MslSamplerNames.GetInlineName(declarator.Name, samplerArguments.Arguments);
					MslSamplerBinding binding = new(name, true);
					binding.IsComparison = MslSamplerNames.IsComparison(samplerArguments.Arguments);
					context.Samplers[declarator.Name] = binding;
				}
				else
				{
					context.ReportUnsupported("local sampler variable");
				}
				continue;
			}
			if (type.Kind is MslTypeKind.Unknown or MslTypeKind.Texture || declaration.Type.PointerDepth > 0 || declaration.Type.IsReference)
			{
				context.ReportUnsupported($"local {declaration.Type} {declarator.Name}");
				lines.Add($"// unsupported: {declaration.Type} {declarator.Name}");
				context.DeclareLocal(declarator.Name, MslType.Unknown);
				continue;
			}

			MslType element = type;
			string dimensions = string.Empty;
			while (element.Kind == MslTypeKind.Array && element.Element is not null)
			{
				dimensions += $"[{element.ArrayLength.ToString(CultureInfo.InvariantCulture)}]";
				element = element.Element;
			}
			string initializer = string.Empty;
			if (declarator.Initializer is { } value)
			{
				MslExpression initialValue = declarator.IsConstructorInitializer && value is MslCallExpression constructor
					? new MslCallExpression(new MslIdentifierExpression(declaration.Type.Name), [], constructor.Arguments)
					: value;
				initializer = " = " + expressions.Translate(initialValue, type).Wrap(MslPrecedence.Assignment);
			}
			else if (context.InitializeLocals && element.IsNumeric && type.Kind != MslTypeKind.Array)
			{
				initializer = " = 0";
			}
			string qualifier = isStatic ? "static const " : declaration.Type.IsConst ? "const " : string.Empty;
			string typeName = context.GetHlslTypeName(element);
			string hlslName = context.DeclareLocal(declarator.Name, type);
			lines.Add($"{qualifier}{typeName} {hlslName}{dimensions}{initializer};");
		}
		return lines;
	}
}
