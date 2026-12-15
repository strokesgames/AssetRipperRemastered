namespace AssetRipper.ShaderDecompiler.Gles;

/// <summary>
/// Finds whether the x and y a vertex stage writes to gl_Position come from the vertex index alone.
/// </summary>
/// <remarks>
/// <para>
/// Unity's fullscreen triangle (<c>GetFullScreenTriangleVertexPosition</c>) and the quad its blits and lens flare occlusion scale to
/// the whole viewport (<c>GetQuadVertexPosition</c>) are computed from the vertex index and constants only, so they cover the same
/// clip space rectangle on every API. A quad that uniforms place, such as a lens flare, is another shape: its uniforms carry a screen
/// position that means the same on every API, and flipping it would mirror it (see <see cref="GlesClipSpace"/>).
/// </para>
/// <para>
/// The analysis follows the values of main statement by statement, per variable and vector component. A value is clean when it is
/// made of literals, the vertex index and clean values, through operators, constructors, built-in functions and user functions that
/// read only their parameters. Everything else is not: uniforms, inputs, buffers, textures, other built-in variables, and every value
/// written under a condition, or in a loop, that is not clean. Branches merge by keeping a component unclean when either path leaves
/// it so, and loops repeat until their state stops changing.
/// </para>
/// </remarks>
internal static class GlslVertexIndexPosition
{
	private const int AllComponents = 0xF;

	/// <summary>
	/// The x and y components of a vector.
	/// </summary>
	private const int PlaneComponents = 0x3;

	/// <summary>
	/// How often a loop body is followed before its state counts as unknown.
	/// </summary>
	private const int MaxLoopPasses = 16;

	private const string Position = "gl_Position";

	private static readonly string[] VertexIndexNames = ["gl_VertexID", "gl_VertexIndex"];

	/// <summary>
	/// The built-in functions with out parameters.
	/// </summary>
	private static readonly string[] OutParameterFunctions = ["modf", "frexp", "uaddCarry", "usubBorrow", "umulExtended", "imulExtended"];

	/// <summary>
	/// Whether every write of gl_Position's x or y in <paramref name="vertex"/> is computed from the vertex index and constants only,
	/// and there is at least one.
	/// </summary>
	public static bool IsComputedFromVertexIndex(GlslTranslationUnit vertex)
	{
		return new Analysis(vertex).Run();
	}

	/// <summary>
	/// The bits of the components a swizzle names, or false when <paramref name="member"/> is not a swizzle.
	/// </summary>
	private static bool TryGetComponents(string member, out int mask)
	{
		mask = 0;
		if (member.Length is 0 or > 4)
		{
			return false;
		}
		foreach (char c in member)
		{
			int index = c switch
			{
				'x' or 'r' or 's' => 0,
				'y' or 'g' or 't' => 1,
				'z' or 'b' or 'p' => 2,
				'w' or 'a' or 'q' => 3,
				_ => -1,
			};
			if (index < 0)
			{
				mask = 0;
				return false;
			}
			mask |= 1 << index;
		}
		return true;
	}

	/// <summary>
	/// The variable an assigned location belongs to, or null.
	/// </summary>
	private static string? FindRoot(GlslExpression expression)
	{
		return expression switch
		{
			GlslIdentifierExpression identifier => identifier.Name,
			GlslMemberExpression member => FindRoot(member.Target),
			GlslIndexExpression index => FindRoot(index.Target),
			_ => null,
		};
	}

	/// <summary>
	/// The state of one analysis: the unclean components of each variable main can assign.
	/// </summary>
	private sealed class Analysis
	{
		private readonly GlslFunctionDefinition? main;
		private readonly List<GlslFunctionDefinition> functions = [];
		private readonly HashSet<string> userFunctions = new(StringComparer.Ordinal);
		private readonly HashSet<string> pureFunctions = new(StringComparer.Ordinal);
		private readonly HashSet<string> globalNames = new(StringComparer.Ordinal);
		private readonly HashSet<string> cleanConstants = new(StringComparer.Ordinal);
		private readonly List<GlslDeclarator> globalTemporaries = [];
		private readonly HashSet<string> tracked = new(StringComparer.Ordinal);
		private Dictionary<string, int> unclean = new(StringComparer.Ordinal);
		private bool positionWritten;
		private bool positionUnclean;
		private bool uncleanJump;
		private bool shadowsGlobal;

		public Analysis(GlslTranslationUnit vertex)
		{
			List<GlslVariableDeclaration> constants = [];
			foreach (GlslExternalDeclaration declaration in vertex.Declarations)
			{
				switch (declaration)
				{
					case GlslVariableDeclaration variable:
						foreach (GlslDeclarator declarator in variable.Declarators)
						{
							globalNames.Add(declarator.Name);
							// Temporaries and outputs hold only what main writes to them.
							if (variable.Qualifiers.Storage is "" or "out" or "varying")
							{
								globalTemporaries.Add(declarator);
							}
						}
						if (variable.Qualifiers.Storage == "const")
						{
							constants.Add(variable);
						}
						break;
					case GlslBlockDefinition block:
						if (block.InstanceName is not null)
						{
							globalNames.Add(block.InstanceName);
						}
						foreach (GlslVariableDeclaration member in block.Members)
						{
							foreach (GlslDeclarator declarator in member.Declarators)
							{
								globalNames.Add(declarator.Name);
							}
						}
						break;
					case GlslFunctionDefinition function when function.Name == "main":
						main = function.Body is null ? main : function;
						break;
					case GlslFunctionDefinition function:
						userFunctions.Add(function.Name);
						if (function.Body is not null)
						{
							functions.Add(function);
						}
						break;
				}
			}
			FindPureFunctions();
			foreach (GlslVariableDeclaration constant in constants)
			{
				foreach (GlslDeclarator declarator in constant.Declarators)
				{
					if (declarator.Initializer is not null && Evaluate(declarator.Initializer, false))
					{
						cleanConstants.Add(declarator.Name);
					}
				}
			}
		}

		public bool Run()
		{
			if (main is null)
			{
				return false;
			}
			foreach (GlslFunctionDefinition function in functions)
			{
				HashSet<string> names = new(StringComparer.Ordinal);
				GlslIdentifierCollector.Collect(function.Body, names);
				if (names.Contains(Position))
				{
					// Only main is followed.
					return false;
				}
			}
			tracked.Add(Position);
			foreach (GlslDeclarator temporary in globalTemporaries)
			{
				tracked.Add(temporary.Name);
			}
			foreach (GlslDeclarator temporary in globalTemporaries)
			{
				if (temporary.Initializer is not null && !Evaluate(temporary.Initializer, false))
				{
					unclean[temporary.Name] = AllComponents;
				}
			}
			Walk(main.Body, false);
			return positionWritten && !positionUnclean && !shadowsGlobal;
		}

		/// <summary>
		/// Finds the program's own functions that read nothing but their parameters, their locals and other such functions.
		/// </summary>
		private void FindPureFunctions()
		{
			pureFunctions.UnionWith(functions.Select(f => f.Name));
			bool changed = true;
			while (changed)
			{
				changed = false;
				foreach (GlslFunctionDefinition function in functions)
				{
					if (!pureFunctions.Contains(function.Name))
					{
						continue;
					}
					HashSet<string> names = new(StringComparer.Ordinal);
					GlslIdentifierCollector.Collect(function.Body, names);
					bool pure = names.All(name => !globalNames.Contains(name)
						&& !name.StartsWith("gl_", StringComparison.Ordinal)
						&& (!userFunctions.Contains(name) || pureFunctions.Contains(name)));
					if (!pure)
					{
						pureFunctions.Remove(function.Name);
						changed = true;
					}
				}
			}
		}

		private void Walk(GlslStatement? statement, bool control)
		{
			switch (statement)
			{
				case GlslBlockStatement block:
					foreach (GlslStatement inner in block.Statements)
					{
						Walk(inner, control);
					}
					break;
				case GlslDeclarationStatement declaration:
					Declare(declaration.Declaration, control);
					break;
				case GlslExpressionStatement expression:
					Evaluate(expression.Expression, control);
					break;
				case GlslIfStatement conditional:
					{
						bool branchControl = !Evaluate(conditional.Condition, control) || control;
						Dictionary<string, int> before = new(unclean, StringComparer.Ordinal);
						Walk(conditional.Then, branchControl);
						Dictionary<string, int> afterThen = unclean;
						unclean = before;
						Walk(conditional.Else, branchControl);
						Merge(afterThen);
					}
					break;
				case GlslForStatement loop:
					Walk(loop.Initializer, control);
					WalkLoop(loop.Condition, loop.Body, loop.Step, control);
					break;
				case GlslWhileStatement loop:
					WalkLoop(loop.Condition, loop.Body, null, control);
					break;
				case GlslDoWhileStatement loop:
					WalkLoop(loop.Condition, loop.Body, null, control);
					break;
				case GlslSwitchStatement switchStatement:
					{
						bool caseControl = !Evaluate(switchStatement.Selector, control) || control;
						Dictionary<string, int> entry = new(unclean, StringComparer.Ordinal);
						foreach (GlslStatement inner in switchStatement.Body)
						{
							if (inner is GlslCaseLabelStatement)
							{
								// Each case is also entered from the selector.
								Merge(entry);
							}
							else
							{
								Walk(inner, caseControl);
							}
						}
						Merge(entry);
					}
					break;
				case GlslJumpStatement jump:
					if (jump.Value is not null)
					{
						Evaluate(jump.Value, control);
					}
					if (control)
					{
						uncleanJump = true;
					}
					break;
			}
		}

		/// <summary>
		/// Follows a loop until its state stops changing. A jump under an unclean condition makes the whole loop unclean, since how
		/// often the body runs then depends on it.
		/// </summary>
		private void WalkLoop(GlslExpression? condition, GlslStatement body, GlslExpression? step, bool control)
		{
			Dictionary<string, int> entry = new(unclean, StringComparer.Ordinal);
			for (int pass = 0; pass < MaxLoopPasses; pass++)
			{
				Dictionary<string, int> start = new(unclean, StringComparer.Ordinal);
				bool loopControl = control;
				if (condition is not null)
				{
					loopControl = !Evaluate(condition, control) || loopControl;
				}
				bool outerJump = uncleanJump;
				uncleanJump = false;
				Walk(body, loopControl);
				if (step is not null)
				{
					Evaluate(step, loopControl);
				}
				bool jumped = uncleanJump;
				uncleanJump = outerJump || jumped;
				if (jumped && !loopControl)
				{
					unclean = entry;
					WalkLoop(condition, body, step, true);
					return;
				}
				Merge(start);
				if (IsSame(start))
				{
					return;
				}
			}
			foreach (string name in tracked)
			{
				unclean[name] = AllComponents;
			}
		}

		private void Declare(GlslVariableDeclaration declaration, bool control)
		{
			foreach (GlslDeclarator declarator in declaration.Declarators)
			{
				if (globalNames.Contains(declarator.Name) && !tracked.Contains(declarator.Name))
				{
					// A local that hides a uniform or an input: the analysis knows names, not scopes.
					shadowsGlobal = true;
				}
				bool clean = declarator.Initializer is null || (Evaluate(declarator.Initializer, control) && !control);
				// A name declared again (in a loop body or a nested scope) keeps what is known about it from before.
				int previous = tracked.Add(declarator.Name) ? 0 : unclean.GetValueOrDefault(declarator.Name);
				unclean[declarator.Name] = previous | (clean ? 0 : AllComponents);
			}
		}

		/// <summary>
		/// Follows an expression's writes and returns whether its value is clean.
		/// </summary>
		private bool Evaluate(GlslExpression expression, bool control)
		{
			switch (expression)
			{
				case GlslLiteralExpression:
					return true;
				case GlslIdentifierExpression identifier:
					return IsClean(identifier.Name, AllComponents);
				case GlslMemberExpression { Target: GlslIdentifierExpression root } member when tracked.Contains(root.Name) && TryGetComponents(member.Member, out int mask):
					return IsClean(root.Name, mask);
				case GlslMemberExpression member:
					return Evaluate(member.Target, control);
				case GlslIndexExpression index:
					{
						bool target = Evaluate(index.Target, control);
						return Evaluate(index.Index, control) && target;
					}
				case GlslUnaryExpression unary:
					{
						bool operand = Evaluate(unary.Operand, control);
						if (unary.Operator is "++" or "--")
						{
							Write(unary.Operand, operand && !control);
						}
						return operand;
					}
				case GlslBinaryExpression binary:
					{
						bool left = Evaluate(binary.Left, control);
						// The right side of && and || runs only for some values of the left side.
						bool rightControl = binary.Operator is "&&" or "||" ? !left || control : control;
						return Evaluate(binary.Right, rightControl) && left;
					}
				case GlslConditionalExpression conditional:
					{
						bool condition = Evaluate(conditional.Condition, control);
						bool branchControl = !condition || control;
						bool whenTrue = Evaluate(conditional.WhenTrue, branchControl);
						bool whenFalse = Evaluate(conditional.WhenFalse, branchControl);
						return condition && whenTrue && whenFalse;
					}
				case GlslAssignmentExpression assignment:
					{
						bool value = Evaluate(assignment.Value, control);
						if (assignment.Operator != "=")
						{
							value = Evaluate(assignment.Target, control) && value;
						}
						bool location = EvaluateSubscripts(assignment.Target, control);
						Write(assignment.Target, value && location && !control);
						return value;
					}
				case GlslCallExpression call:
					return EvaluateCall(call, control);
				case GlslSequenceExpression sequence:
					{
						bool last = true;
						foreach (GlslExpression inner in sequence.Expressions)
						{
							last = Evaluate(inner, control);
						}
						return last;
					}
				default:
					return false;
			}
		}

		private bool EvaluateCall(GlslCallExpression call, bool control)
		{
			bool clean = true;
			foreach (GlslExpression argument in call.Arguments)
			{
				clean = Evaluate(argument, control) && clean;
			}
			if (call.ArraySize is not null)
			{
				clean = Evaluate(call.ArraySize, control) && clean;
			}
			if (userFunctions.Contains(call.Callee) && !pureFunctions.Contains(call.Callee))
			{
				// The function can read and write any global.
				foreach (GlslDeclarator temporary in globalTemporaries)
				{
					unclean[temporary.Name] = AllComponents;
				}
				clean = false;
			}
			for (int i = 0; i < call.Arguments.Count; i++)
			{
				if (IsWrittenArgument(call, i))
				{
					Write(call.Arguments[i], clean && !control);
				}
			}
			return clean;
		}

		/// <summary>
		/// Whether a call may write its argument <paramref name="index"/>: an out or inout parameter of a user function, or any argument
		/// of a built-in function with out parameters.
		/// </summary>
		private bool IsWrittenArgument(GlslCallExpression call, int index)
		{
			if (OutParameterFunctions.Contains(call.Callee, StringComparer.Ordinal))
			{
				return FindRoot(call.Arguments[index]) is not null;
			}
			return functions.Any(f => f.Name == call.Callee && f.Parameters.Count == call.Arguments.Count && f.Parameters[index].Qualifier is "out" or "inout");
		}

		/// <summary>
		/// Follows the subscripts of an assigned location and returns whether they are all clean.
		/// </summary>
		private bool EvaluateSubscripts(GlslExpression target, bool control)
		{
			switch (target)
			{
				case GlslMemberExpression member:
					return EvaluateSubscripts(member.Target, control);
				case GlslIndexExpression index:
					{
						bool inner = EvaluateSubscripts(index.Target, control);
						return Evaluate(index.Index, control) && inner;
					}
				default:
					return true;
			}
		}

		private void Write(GlslExpression target, bool clean)
		{
			switch (target)
			{
				case GlslIdentifierExpression identifier:
					SetComponents(identifier.Name, AllComponents, clean);
					break;
				case GlslMemberExpression { Target: GlslIdentifierExpression root } member when TryGetComponents(member.Member, out int mask):
					SetComponents(root.Name, mask, clean);
					break;
				default:
					// A write of part of a variable (an element or a struct member) can only make it unclean.
					string? name = FindRoot(target);
					if (name is not null)
					{
						if (name == Position)
						{
							positionWritten = true;
							positionUnclean |= !clean;
						}
						if (!clean && tracked.Contains(name))
						{
							unclean[name] = AllComponents;
						}
					}
					break;
			}
		}

		private void SetComponents(string name, int mask, bool clean)
		{
			if (name == Position && (mask & PlaneComponents) != 0)
			{
				positionWritten = true;
				positionUnclean |= !clean;
			}
			if (!tracked.Contains(name))
			{
				return;
			}
			int current = unclean.GetValueOrDefault(name);
			unclean[name] = clean ? current & ~mask : current | mask;
		}

		private bool IsClean(string name, int mask)
		{
			if (VertexIndexNames.Contains(name, StringComparer.Ordinal))
			{
				return true;
			}
			if (tracked.Contains(name))
			{
				return (unclean.GetValueOrDefault(name) & mask) == 0;
			}
			return cleanConstants.Contains(name);
		}

		/// <summary>
		/// Keeps every component unclean that is unclean in <paramref name="other"/>.
		/// </summary>
		private void Merge(Dictionary<string, int> other)
		{
			foreach ((string name, int mask) in other)
			{
				unclean[name] = unclean.GetValueOrDefault(name) | mask;
			}
		}

		private bool IsSame(Dictionary<string, int> other)
		{
			foreach ((string name, int mask) in unclean)
			{
				if (other.GetValueOrDefault(name) != mask)
				{
					return false;
				}
			}
			return other.All(pair => unclean.GetValueOrDefault(pair.Key) == pair.Value);
		}
	}
}
