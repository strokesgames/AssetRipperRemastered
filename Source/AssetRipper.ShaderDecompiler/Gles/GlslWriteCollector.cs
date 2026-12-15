namespace AssetRipper.ShaderDecompiler.Gles;

/// <summary>
/// Collects the variables an AST fragment may write: the roots of assignment targets, of increments and decrements, and of the
/// arguments of user functions, which can be out or inout parameters.
/// </summary>
/// <remarks>
/// The result is conservative: a variable passed to a user function counts as written even when the parameter is an in parameter.
/// </remarks>
internal static class GlslWriteCollector
{
	/// <summary>
	/// Adds the variables <paramref name="statement"/> may write to <paramref name="names"/>.
	/// </summary>
	/// <param name="statement">The statement.</param>
	/// <param name="userFunctions">The names of the functions the program defines.</param>
	/// <param name="names">The written variables.</param>
	public static void Collect(GlslStatement? statement, IReadOnlySet<string> userFunctions, HashSet<string> names)
	{
		switch (statement)
		{
			case GlslBlockStatement block:
				foreach (GlslStatement inner in block.Statements)
				{
					Collect(inner, userFunctions, names);
				}
				break;
			case GlslDeclarationStatement declaration:
				foreach (GlslDeclarator declarator in declaration.Declaration.Declarators)
				{
					Collect(declarator.Initializer, userFunctions, names);
				}
				break;
			case GlslExpressionStatement expression:
				Collect(expression.Expression, userFunctions, names);
				break;
			case GlslIfStatement conditional:
				Collect(conditional.Condition, userFunctions, names);
				Collect(conditional.Then, userFunctions, names);
				Collect(conditional.Else, userFunctions, names);
				break;
			case GlslForStatement loop:
				Collect(loop.Initializer, userFunctions, names);
				Collect(loop.Condition, userFunctions, names);
				Collect(loop.Step, userFunctions, names);
				Collect(loop.Body, userFunctions, names);
				break;
			case GlslWhileStatement loop:
				Collect(loop.Condition, userFunctions, names);
				Collect(loop.Body, userFunctions, names);
				break;
			case GlslDoWhileStatement loop:
				Collect(loop.Body, userFunctions, names);
				Collect(loop.Condition, userFunctions, names);
				break;
			case GlslSwitchStatement switchStatement:
				Collect(switchStatement.Selector, userFunctions, names);
				foreach (GlslStatement inner in switchStatement.Body)
				{
					Collect(inner, userFunctions, names);
				}
				break;
			case GlslJumpStatement jump:
				Collect(jump.Value, userFunctions, names);
				break;
		}
	}

	/// <summary>
	/// Adds the variables <paramref name="expression"/> may write to <paramref name="names"/>.
	/// </summary>
	public static void Collect(GlslExpression? expression, IReadOnlySet<string> userFunctions, HashSet<string> names)
	{
		switch (expression)
		{
			case GlslAssignmentExpression assignment:
				AddRoot(assignment.Target, names);
				Collect(assignment.Target, userFunctions, names);
				Collect(assignment.Value, userFunctions, names);
				break;
			case GlslUnaryExpression unary:
				if (unary.Operator is "++" or "--")
				{
					AddRoot(unary.Operand, names);
				}
				Collect(unary.Operand, userFunctions, names);
				break;
			case GlslBinaryExpression binary:
				Collect(binary.Left, userFunctions, names);
				Collect(binary.Right, userFunctions, names);
				break;
			case GlslConditionalExpression conditional:
				Collect(conditional.Condition, userFunctions, names);
				Collect(conditional.WhenTrue, userFunctions, names);
				Collect(conditional.WhenFalse, userFunctions, names);
				break;
			case GlslCallExpression call:
				foreach (GlslExpression argument in call.Arguments)
				{
					if (userFunctions.Contains(call.Callee))
					{
						AddRoot(argument, names);
					}
					Collect(argument, userFunctions, names);
				}
				break;
			case GlslIndexExpression index:
				Collect(index.Target, userFunctions, names);
				Collect(index.Index, userFunctions, names);
				break;
			case GlslMemberExpression member:
				Collect(member.Target, userFunctions, names);
				break;
			case GlslSequenceExpression sequence:
				foreach (GlslExpression inner in sequence.Expressions)
				{
					Collect(inner, userFunctions, names);
				}
				break;
		}
	}

	/// <summary>
	/// The variable an lvalue such as <c>a.xy</c> or <c>a[i].b</c> belongs to.
	/// </summary>
	private static void AddRoot(GlslExpression target, HashSet<string> names)
	{
		GlslExpression current = target;
		while (true)
		{
			switch (current)
			{
				case GlslIdentifierExpression identifier:
					names.Add(identifier.Name);
					return;
				case GlslMemberExpression member:
					current = member.Target;
					break;
				case GlslIndexExpression index:
					current = index.Target;
					break;
				default:
					return;
			}
		}
	}
}
