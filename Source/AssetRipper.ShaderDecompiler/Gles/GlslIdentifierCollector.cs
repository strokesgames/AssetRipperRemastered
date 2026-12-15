namespace AssetRipper.ShaderDecompiler.Gles;

/// <summary>
/// Collects the identifiers an AST fragment references.
/// </summary>
internal static class GlslIdentifierCollector
{
	/// <summary>
	/// Adds every identifier referenced in <paramref name="statement"/> to <paramref name="names"/>.
	/// </summary>
	public static void Collect(GlslStatement? statement, HashSet<string> names)
	{
		switch (statement)
		{
			case GlslBlockStatement block:
				foreach (GlslStatement inner in block.Statements)
				{
					Collect(inner, names);
				}
				break;
			case GlslDeclarationStatement declaration:
				Collect(declaration.Declaration, names);
				break;
			case GlslExpressionStatement expression:
				Collect(expression.Expression, names);
				break;
			case GlslIfStatement conditional:
				Collect(conditional.Condition, names);
				Collect(conditional.Then, names);
				Collect(conditional.Else, names);
				break;
			case GlslForStatement loop:
				Collect(loop.Initializer, names);
				Collect(loop.Condition, names);
				Collect(loop.Step, names);
				Collect(loop.Body, names);
				break;
			case GlslWhileStatement loop:
				Collect(loop.Condition, names);
				Collect(loop.Body, names);
				break;
			case GlslDoWhileStatement loop:
				Collect(loop.Body, names);
				Collect(loop.Condition, names);
				break;
			case GlslSwitchStatement switchStatement:
				Collect(switchStatement.Selector, names);
				foreach (GlslStatement inner in switchStatement.Body)
				{
					Collect(inner, names);
				}
				break;
			case GlslCaseLabelStatement label:
				Collect(label.Value, names);
				break;
			case GlslJumpStatement jump:
				Collect(jump.Value, names);
				break;
		}
	}

	/// <summary>
	/// Adds the identifiers of a declaration: the declared names and everything in sizes and initializers.
	/// </summary>
	public static void Collect(GlslVariableDeclaration declaration, HashSet<string> names)
	{
		foreach (GlslDeclarator declarator in declaration.Declarators)
		{
			names.Add(declarator.Name);
			Collect(declarator.ArraySize, names);
			Collect(declarator.Initializer, names);
		}
	}

	/// <summary>
	/// Adds every identifier referenced in <paramref name="expression"/> to <paramref name="names"/>.
	/// </summary>
	public static void Collect(GlslExpression? expression, HashSet<string> names)
	{
		switch (expression)
		{
			case GlslIdentifierExpression identifier:
				names.Add(identifier.Name);
				break;
			case GlslUnaryExpression unary:
				Collect(unary.Operand, names);
				break;
			case GlslBinaryExpression binary:
				Collect(binary.Left, names);
				Collect(binary.Right, names);
				break;
			case GlslAssignmentExpression assignment:
				Collect(assignment.Target, names);
				Collect(assignment.Value, names);
				break;
			case GlslConditionalExpression conditional:
				Collect(conditional.Condition, names);
				Collect(conditional.WhenTrue, names);
				Collect(conditional.WhenFalse, names);
				break;
			case GlslCallExpression call:
				names.Add(call.Callee);
				foreach (GlslExpression argument in call.Arguments)
				{
					Collect(argument, names);
				}
				break;
			case GlslIndexExpression index:
				Collect(index.Target, names);
				Collect(index.Index, names);
				break;
			case GlslMemberExpression member:
				Collect(member.Target, names);
				break;
			case GlslSequenceExpression sequence:
				foreach (GlslExpression inner in sequence.Expressions)
				{
					Collect(inner, names);
				}
				break;
		}
	}
}
