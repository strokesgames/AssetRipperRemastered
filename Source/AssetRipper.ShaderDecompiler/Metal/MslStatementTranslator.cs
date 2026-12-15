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

	/// <summary>
	/// Translates an expression of a statement, writing the statements it needs first (see
	/// <see cref="MslStageContext.HoistedStatements"/>) to <paramref name="output"/>.
	/// </summary>
	private MslEmitted TranslateHoisted(MslExpression expression, List<string> output, string prefix, MslType? expected = null)
	{
		return TranslateHoisted(() => expressions.Translate(expression, expected), output, prefix);
	}

	/// <summary>
	/// Translates an expression where no statement can be placed before it, such as a loop condition.
	/// </summary>
	private MslEmitted TranslateInPlace(MslExpression expression)
	{
		List<string>? saved = context.HoistedStatements;
		context.HoistedStatements = null;
		try
		{
			return expressions.Translate(expression);
		}
		finally
		{
			context.HoistedStatements = saved;
		}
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
				{
					List<string>? saved = context.HoistedStatements;
					List<string> hoisted = [];
					context.HoistedStatements = hoisted;
					try
					{
						List<string> lines = TranslateDeclaration(declaration);
						output.AddRange(hoisted.Concat(lines).Select(line => prefix + line));
					}
					finally
					{
						context.HoistedStatements = saved;
					}
				}
				break;
			case MslExpressionStatement { Expression: MslCallExpression { FunctionName: "discard_fragment" } }:
				output.Add(prefix + "discard;");
				break;
			case MslExpressionStatement { Expression: MslCallExpression { FunctionName: { } atomic } call } when MslAtomicFunctions.IsAtomicFunction(MslBuiltinFunctions.StripMathNamespace(atomic)):
				{
					// The previous value of an atomic function used as a statement is not needed.
					List<string> lines = [];
					string text = TranslateHoisted(() => expressions.Atomics.TranslateStatement(MslBuiltinFunctions.StripMathNamespace(atomic), call.Arguments), lines, prefix);
					output.AddRange(lines);
					output.Add(prefix + text + ";");
				}
				break;
			case MslExpressionStatement expressionStatement:
				{
					string text = TranslateHoisted(expressionStatement.Expression, output, prefix).Text;
					output.Add(prefix + text + ";");
				}
				break;
			case MslIfStatement ifStatement:
				TranslateIf(ifStatement, output, indent, prefix);
				break;
			case MslWhileStatement whileStatement:
				output.Add($"{prefix}while ({TranslateInPlace(whileStatement.Condition).Text})");
				TranslateBraced(whileStatement.Body, output, indent);
				break;
			case MslDoWhileStatement doWhile when GetStrongCompareExchange(doWhile) is { } exchange:
				// SPIRV-Cross repeats a weak compare and exchange until it succeeds or the value differs; HLSL's is strong.
				TranslateStatement(doWhile.Body, output, indent);
				TranslateStatement(new MslExpressionStatement(exchange), output, indent);
				break;
			case MslDoWhileStatement doWhile:
				output.Add(prefix + "do");
				TranslateBraced(doWhile.Body, output, indent);
				output.Add($"{prefix}while ({TranslateInPlace(doWhile.Condition).Text});");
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
				{
					string text = TranslateHoisted(returnStatement.Value, output, prefix, returnType).Text;
					output.Add($"{prefix}return {text};");
				}
				break;
			default:
				context.ReportUnsupported(statement.GetType().Name);
				break;
		}
	}

	/// <summary>
	/// Runs <paramref name="translate"/> and writes the statements it hoisted to <paramref name="output"/>, before the caller's line.
	/// </summary>
	private T TranslateHoisted<T>(Func<T> translate, List<string> output, string prefix)
	{
		List<string>? saved = context.HoistedStatements;
		List<string> hoisted = [];
		context.HoistedStatements = hoisted;
		try
		{
			T result = translate();
			output.AddRange(hoisted.Select(line => prefix + line));
			return result;
		}
		finally
		{
			context.HoistedStatements = saved;
		}
	}

	/// <summary>
	/// The compare and exchange of SPIRV-Cross's strong exchange loop,
	/// <c>do { expected = value; } while (!atomic_compare_exchange_weak_explicit(p, &amp;expected, ...) &amp;&amp; expected == value);</c>,
	/// or null when <paramref name="loop"/> is another loop.
	/// </summary>
	/// <remarks>
	/// Only that exact shape repeats nothing but the exchange. Any other loop around a compare and exchange, such as a
	/// compare-and-swap loop that computes the desired value from the expected one, is translated as a loop, which reports the
	/// exchange in its condition.
	/// </remarks>
	private static MslCallExpression? GetStrongCompareExchange(MslDoWhileStatement loop)
	{
		if (loop.Condition is not MslBinaryExpression
			{
				Operator: "&&",
				Left: MslUnaryExpression { Operator: "!", Operand: MslCallExpression { FunctionName: "atomic_compare_exchange_weak_explicit", Arguments.Count: >= 3 } call },
				Right: MslBinaryExpression { Operator: "==", Left: MslIdentifierExpression expected, Right: { } comparator },
			})
		{
			return null;
		}
		if (call.Arguments[1] is not MslUnaryExpression { Operator: "&", Operand: MslIdentifierExpression exchanged } || !string.Equals(exchanged.Name, expected.Name, StringComparison.Ordinal))
		{
			return null;
		}
		MslStatement body = loop.Body is MslBlockStatement { Statements.Count: 1 } block ? block.Statements[0] : loop.Body;
		return body is MslExpressionStatement { Expression: MslAssignmentExpression { Operator: "=", Target: MslIdentifierExpression assigned, Value: { } value } }
			&& string.Equals(assigned.Name, expected.Name, StringComparison.Ordinal)
			&& MslExpressionEquality.AreEqual(value, comparator)
			? call
			: null;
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

		string test = TranslateHoisted(ifStatement.Condition, output, prefix).Text;
		output.Add($"{prefix}if ({test})");
		TranslateBraced(ifStatement.Then, output, indent);
		MslStatement? otherwise = ifStatement.Else;
		while (otherwise is MslIfStatement elseIf && context.Constants.TryEvaluate(elseIf.Condition) is null)
		{
			output.Add($"{prefix}else if ({TranslateInPlace(elseIf.Condition).Text})");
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
		List<string>? saved = context.HoistedStatements;
		context.HoistedStatements = null;
		string initializer = forStatement.Initializer switch
		{
			null => string.Empty,
			MslDeclarationStatement declaration => string.Join(" ", TranslateDeclaration(declaration)).TrimEnd(';'),
			MslExpressionStatement expression => expressions.Translate(expression.Expression).Text,
			_ => string.Empty,
		};
		context.HoistedStatements = saved;
		string condition = forStatement.Condition is null ? string.Empty : TranslateInPlace(forStatement.Condition).Text;
		string increment = forStatement.Increment is null ? string.Empty : TranslateInPlace(forStatement.Increment).Text;
		output.Add($"{prefix}for ({initializer}; {condition}; {increment})");
		TranslateBraced(forStatement.Body, output, indent);
		context.PopScope();
	}

	private void TranslateSwitch(MslSwitchStatement switchStatement, List<string> output, int indent, string prefix)
	{
		string value = TranslateHoisted(switchStatement.Value, output, prefix).Text;
		output.Add($"{prefix}switch ({value})");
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
			if (declaration.Type.AddressSpace == "threadgroup" && declaration.Type.PointerDepth == 0 && !declaration.Type.IsReference && type.Kind != MslTypeKind.Unknown && context.IsKernel)
			{
				// Threadgroup memory is declared inside MSL kernels and at program scope in HLSL.
				MslType shared = type;
				string sharedDimensions = string.Empty;
				while (shared.Kind == MslTypeKind.Array && shared.Element is not null)
				{
					sharedDimensions += $"[{shared.ArrayLength.ToString(CultureInfo.InvariantCulture)}]";
					shared = shared.Element;
				}
				string sharedName = context.DeclareLocal(declarator.Name, type);
				context.DeclareGroupShared(sharedName, $"groupshared {context.GetHlslTypeName(shared)} {sharedName}{sharedDimensions};");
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
