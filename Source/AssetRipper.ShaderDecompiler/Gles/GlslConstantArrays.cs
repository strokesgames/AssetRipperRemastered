namespace AssetRipper.ShaderDecompiler.Gles;

/// <summary>
/// Finds global arrays that main fills with constants before anything else, as HLSLcc writes immediate constant buffers
/// (<c>vec4 ImmCB_0[4];</c> followed by <c>ImmCB_0[0] = vec4(1.0, 0.0, 0.0, 0.0);</c> and so on).
/// </summary>
/// <remarks>
/// Written as a <c>static const</c> array with an initializer, FXC puts the values in an immediate constant buffer again, as in the
/// original program, instead of filling a temporary array at run time.
/// </remarks>
internal static class GlslConstantArrays
{
	/// <summary>
	/// Finds the constant arrays at the start of <paramref name="main"/>.
	/// </summary>
	/// <param name="main">The body of main.</param>
	/// <param name="candidates">The global array temporaries and their lengths.</param>
	/// <param name="functions">All function bodies, to check that nothing else writes the arrays.</param>
	/// <param name="userFunctions">The names of user functions, which may write an array passed to an out parameter.</param>
	/// <param name="consumed">The number of leading statements of main that the arrays replace.</param>
	/// <returns>The element values of each constant array, by name.</returns>
	public static Dictionary<string, GlslExpression[]> Find(GlslBlockStatement main, IReadOnlyDictionary<string, int> candidates, IEnumerable<GlslBlockStatement> functions, IReadOnlySet<string> userFunctions, out int consumed)
	{
		Dictionary<string, GlslExpression?[]> values = new(StringComparer.Ordinal);
		consumed = 0;
		foreach (GlslStatement statement in main.Statements)
		{
			if (statement is not GlslExpressionStatement { Expression: GlslAssignmentExpression { Operator: "=", Target: GlslIndexExpression { Target: GlslIdentifierExpression array } index } assignment }
				|| !candidates.TryGetValue(array.Name, out int length)
				|| !GlslExpressionTranslator.TryEvaluateConstant(index.Index, out long element)
				|| element < 0 || element >= length
				|| !IsConstant(assignment.Value))
			{
				break;
			}
			if (!values.TryGetValue(array.Name, out GlslExpression?[]? elements))
			{
				elements = new GlslExpression?[length];
				values.Add(array.Name, elements);
			}
			if (elements[element] is not null)
			{
				break;
			}
			elements[element] = assignment.Value;
			consumed++;
		}

		// Arrays that are not completely filled, or that are written later, stay ordinary arrays; then main must keep all statements.
		HashSet<string> writtenLater = new(StringComparer.Ordinal);
		foreach (GlslBlockStatement function in functions)
		{
			IEnumerable<GlslStatement> statements = ReferenceEquals(function, main) ? main.Statements.Skip(consumed) : function.Statements;
			foreach (GlslStatement statement in statements)
			{
				CollectWrites(statement, writtenLater, userFunctions);
			}
		}
		if (values.Any(pair => pair.Value.Any(v => v is null) || writtenLater.Contains(pair.Key)))
		{
			consumed = 0;
			return new Dictionary<string, GlslExpression[]>(StringComparer.Ordinal);
		}
		return values.ToDictionary(pair => pair.Key, pair => pair.Value.Select(v => v!).ToArray(), StringComparer.Ordinal);
	}

	private static bool IsConstant(GlslExpression expression)
	{
		return expression switch
		{
			GlslLiteralExpression => true,
			GlslUnaryExpression { Operator: "-" or "+", IsPostfix: false } unary => IsConstant(unary.Operand),
			GlslCallExpression { IsArrayConstructor: false } call => GlslType.TryParseBuiltin(call.Callee, out GlslType? type) && type.IsNumeric && call.Arguments.All(IsConstant),
			_ => false,
		};
	}

	private static readonly HashSet<string> OutParameterBuiltins = new(["modf", "frexp", "uaddCarry", "usubBorrow", "umulExtended", "imulExtended"], StringComparer.Ordinal);

	private static void CollectWrites(GlslStatement? statement, HashSet<string> names, IReadOnlySet<string> userFunctions)
	{
		switch (statement)
		{
			case GlslExpressionStatement expression:
				CollectWrites(expression.Expression, names, userFunctions);
				break;
			case GlslBlockStatement block:
				foreach (GlslStatement inner in block.Statements)
				{
					CollectWrites(inner, names, userFunctions);
				}
				break;
			case GlslIfStatement conditional:
				CollectWrites(conditional.Condition, names, userFunctions);
				CollectWrites(conditional.Then, names, userFunctions);
				CollectWrites(conditional.Else, names, userFunctions);
				break;
			case GlslForStatement loop:
				CollectWrites(loop.Initializer, names, userFunctions);
				CollectWrites(loop.Condition, names, userFunctions);
				CollectWrites(loop.Step, names, userFunctions);
				CollectWrites(loop.Body, names, userFunctions);
				break;
			case GlslWhileStatement loop:
				CollectWrites(loop.Condition, names, userFunctions);
				CollectWrites(loop.Body, names, userFunctions);
				break;
			case GlslDoWhileStatement loop:
				CollectWrites(loop.Body, names, userFunctions);
				CollectWrites(loop.Condition, names, userFunctions);
				break;
			case GlslSwitchStatement switchStatement:
				CollectWrites(switchStatement.Selector, names, userFunctions);
				foreach (GlslStatement inner in switchStatement.Body)
				{
					CollectWrites(inner, names, userFunctions);
				}
				break;
			case GlslDeclarationStatement declaration:
				foreach (GlslDeclarator declarator in declaration.Declaration.Declarators)
				{
					CollectWrites(declarator.Initializer, names, userFunctions);
				}
				break;
			case GlslJumpStatement jump:
				CollectWrites(jump.Value, names, userFunctions);
				break;
		}
	}

	private static void CollectWrites(GlslExpression? expression, HashSet<string> names, IReadOnlySet<string> userFunctions)
	{
		switch (expression)
		{
			case GlslAssignmentExpression assignment:
				names.Add(RootName(assignment.Target));
				CollectWrites(assignment.Value, names, userFunctions);
				break;
			case GlslUnaryExpression unary:
				if (unary.Operator is "++" or "--")
				{
					names.Add(RootName(unary.Operand));
				}
				CollectWrites(unary.Operand, names, userFunctions);
				break;
			case GlslBinaryExpression binary:
				CollectWrites(binary.Left, names, userFunctions);
				CollectWrites(binary.Right, names, userFunctions);
				break;
			case GlslConditionalExpression conditional:
				CollectWrites(conditional.Condition, names, userFunctions);
				CollectWrites(conditional.WhenTrue, names, userFunctions);
				CollectWrites(conditional.WhenFalse, names, userFunctions);
				break;
			case GlslCallExpression call:
				foreach (GlslExpression argument in call.Arguments)
				{
					// A function with out parameters can write an array passed to it.
					if (userFunctions.Contains(call.Callee) || OutParameterBuiltins.Contains(call.Callee))
					{
						names.Add(RootName(argument));
					}
					CollectWrites(argument, names, userFunctions);
				}
				break;
			case GlslIndexExpression index:
				CollectWrites(index.Target, names, userFunctions);
				CollectWrites(index.Index, names, userFunctions);
				break;
			case GlslMemberExpression member:
				CollectWrites(member.Target, names, userFunctions);
				break;
			case GlslSequenceExpression sequence:
				foreach (GlslExpression inner in sequence.Expressions)
				{
					CollectWrites(inner, names, userFunctions);
				}
				break;
		}
	}

	private static string RootName(GlslExpression expression)
	{
		return expression switch
		{
			GlslIdentifierExpression identifier => identifier.Name,
			GlslIndexExpression index => RootName(index.Target),
			GlslMemberExpression member => RootName(member.Target),
			_ => string.Empty,
		};
	}
}
