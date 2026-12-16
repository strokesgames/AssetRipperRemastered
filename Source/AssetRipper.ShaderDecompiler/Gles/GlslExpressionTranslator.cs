using System.Globalization;
using System.Text;

namespace AssetRipper.ShaderDecompiler.Gles;

/// <summary>
/// Translates GLSL expressions to HLSL, tracking the GLSL type of every subexpression.
/// </summary>
/// <remarks>
/// Most operators are the same in both languages. The differences handled here: matrix products become <c>mul</c> with swapped
/// operands (matrices are stored transposed, see <see cref="GlslType"/>), vector <c>==</c> and <c>!=</c> compare whole values,
/// single-argument constructors become casts, HLSLcc column arrays become matrix columns, and built-in functions are renamed or
/// expanded by <see cref="GlslBuiltinCalls"/> and <see cref="GlslTextureCalls"/>.
/// </remarks>
internal sealed partial class GlslExpressionTranslator
{
	private readonly GlesTranslationContext context;
	private readonly GlslTextureCalls textureCalls;

	/// <summary>
	/// Creates a translator for one stage.
	/// </summary>
	public GlslExpressionTranslator(GlesTranslationContext context)
	{
		this.context = context;
		textureCalls = new GlslTextureCalls(context);
	}

	/// <summary>
	/// Translates an expression.
	/// </summary>
	/// <exception cref="GlslTranslationException">The expression uses something without an HLSL translation.</exception>
	public HlslExpression Translate(GlslExpression expression)
	{
		return expression switch
		{
			GlslLiteralExpression literal => TranslateLiteral(literal),
			GlslIdentifierExpression identifier => TranslateIdentifier(identifier.Name),
			GlslUnaryExpression unary => TranslateUnary(unary),
			GlslBinaryExpression binary => TranslateBinary(binary),
			GlslAssignmentExpression assignment => TranslateAssignment(assignment),
			GlslConditionalExpression conditional => TranslateConditional(conditional),
			GlslCallExpression call => TranslateCall(call, true),
			GlslIndexExpression index => TranslateIndex(index),
			GlslMemberExpression member => TranslateMember(member),
			GlslSequenceExpression sequence => TranslateSequence(sequence),
			_ => throw new GlslTranslationException($"Unsupported expression {expression.GetType().Name}."),
		};
	}

	/// <summary>
	/// Translates an expression whose value is not used, such as an expression statement. An atomic call then needs no temporary for
	/// its original value (see <see cref="GlslAtomicCalls"/>).
	/// </summary>
	/// <exception cref="GlslTranslationException">The expression uses something without an HLSL translation.</exception>
	public HlslExpression TranslateDiscarded(GlslExpression expression)
	{
		return expression is GlslCallExpression call ? TranslateCall(call, false) : Translate(expression);
	}

	/// <summary>
	/// Evaluates a constant integer expression made of literals and arithmetic, or returns false.
	/// </summary>
	public static bool TryEvaluateConstant(GlslExpression expression, out long value)
	{
		switch (expression)
		{
			case GlslLiteralExpression { Type.Base: GlslBaseType.Int or GlslBaseType.UInt } literal:
				return GlslConstantExpression.TryParseInteger(literal.Text, out value);
			case GlslUnaryExpression { Operator: "-", IsPostfix: false } negation when TryEvaluateConstant(negation.Operand, out long operand):
				value = unchecked(-operand);
				return true;
			case GlslUnaryExpression { Operator: "+", IsPostfix: false } plus:
				return TryEvaluateConstant(plus.Operand, out value);
			case GlslCallExpression { Callee: "int" or "uint", Arguments.Count: 1 } cast:
				return TryEvaluateConstant(cast.Arguments[0], out value);
			case GlslBinaryExpression binary when TryEvaluateConstant(binary.Left, out long left) && TryEvaluateConstant(binary.Right, out long right):
				switch (binary.Operator)
				{
					case "+":
						value = unchecked(left + right);
						return true;
					case "-":
						value = unchecked(left - right);
						return true;
					case "*":
						value = unchecked(left * right);
						return true;
					case "/" when right != 0:
						value = left / right;
						return true;
					case "%" when right != 0:
						value = left % right;
						return true;
					case "<<":
						value = unchecked(left << (int)(right & 31));
						return true;
					case ">>":
						value = left >> (int)(right & 31);
						return true;
					case "&":
						value = left & right;
						return true;
					case "|":
						value = left | right;
						return true;
				}
				break;
		}
		value = 0;
		return false;
	}

	private static HlslExpression TranslateLiteral(GlslLiteralExpression literal)
	{
		string text = literal.Text;
		if (literal.Type.Base == GlslBaseType.Float && (text.EndsWith("lf", StringComparison.OrdinalIgnoreCase)))
		{
			text = text[..^2];
		}
		return HlslExpression.Primary(text, literal.Type);
	}

	private HlslExpression TranslateIdentifier(string name)
	{
		GlslSymbol? symbol = context.Find(name);
		if (symbol is null)
		{
			if (GlesBuiltinVariables.TryTranslate(name, context, out HlslExpression builtin))
			{
				if (GlesBuiltinVariables.IsEntryScoped(name))
				{
					context.RequireEntryScope(name);
				}
				return builtin;
			}
			throw new GlslTranslationException(name.StartsWith("gl_", StringComparison.Ordinal)
				? $"The built-in variable {name} has no HLSL translation."
				: $"Unknown identifier '{name}'.");
		}
		if (context.EntryVariables.Contains(name) && context.Globals.TryGetValue(name, out GlslSymbol? global) && ReferenceEquals(symbol, global))
		{
			context.RequireEntryScope(name);
		}
		if (symbol.MatrixColumns is not null)
		{
			throw new GlslTranslationException($"The matrix column array {name} is used without an index.");
		}
		if (symbol.TransposeOnRead)
		{
			return HlslExpression.Primary($"transpose({symbol.Hlsl})", symbol.Type);
		}
		return new HlslExpression(symbol.Hlsl, symbol.Precedence, symbol.Type);
	}

	private HlslExpression TranslateUnary(GlslUnaryExpression unary)
	{
		HlslExpression operand = Translate(unary.Operand);
		if (unary.IsPostfix)
		{
			return new HlslExpression($"{operand.At(HlslPrecedence.Postfix)}{unary.Operator}", HlslPrecedence.Postfix, operand.Type);
		}
		string inner = operand.At(HlslPrecedence.Unary);
		// "- -x" must not become the decrement operator.
		if (inner.Length > 0 && (inner[0] == '-' || inner[0] == '+') && unary.Operator is "-" or "+" or "--" or "++")
		{
			inner = $"({inner})";
		}
		GlslType type = unary.Operator == "!" ? GlslType.Bool : operand.Type;
		return new HlslExpression($"{unary.Operator}{inner}", HlslPrecedence.Unary, type);
	}

	private HlslExpression TranslateBinary(GlslBinaryExpression binary)
	{
		HlslExpression left = Translate(binary.Left);
		HlslExpression right = binary.Operator is "&&" or "||" ? TranslateConditionalOperand(binary.Right) : Translate(binary.Right);
		return Combine(binary.Operator, left, right);
	}

	/// <summary>
	/// Translates an operand that runs only under a condition. Statements it needs first cannot be moved before the whole statement.
	/// </summary>
	private HlslExpression TranslateConditionalOperand(GlslExpression operand)
	{
		int pending = context.PendingStatements.Count;
		HlslExpression result = Translate(operand);
		if (context.PendingStatements.Count != pending)
		{
			throw new GlslTranslationException("An atomic operation that runs only under a condition inside an expression is not supported.");
		}
		return result;
	}

	/// <summary>
	/// Combines two translated operands with a GLSL binary operator.
	/// </summary>
	private static HlslExpression Combine(string op, HlslExpression left, HlslExpression right)
	{
		if (op == "*" && (left.Type.IsMatrix || right.Type.IsMatrix) && !left.Type.IsScalar && !right.Type.IsScalar)
		{
			return MultiplyMatrix(left, right);
		}
		if (op is "==" or "!=" && (left.Type.ComponentCount > 1 || right.Type.ComponentCount > 1))
		{
			string function = op == "==" ? "all" : "any";
			return HlslExpression.Primary($"{function}({left.At(HlslPrecedence.Relational)} {op} {right.At(HlslPrecedence.Relational)})", GlslType.Bool);
		}
		if (op == "^^")
		{
			return new HlslExpression($"{left.At(HlslPrecedence.Relational)} != {right.At(HlslPrecedence.Relational)}", HlslPrecedence.Equality, GlslType.Bool);
		}

		int precedence = HlslPrecedence.Of(op);
		// Mixed bitwise and shift operators get parentheses although the precedence would not need them, as in C.
		bool bitwise = precedence is >= HlslPrecedence.BitwiseOr and <= HlslPrecedence.BitwiseAnd or HlslPrecedence.Shift;
		int leftMinimum = bitwise && IsBitwise(left.Precedence) && left.Precedence != precedence ? HlslPrecedence.Primary : precedence;
		int rightMinimum = bitwise && IsBitwise(right.Precedence) ? HlslPrecedence.Primary : precedence + 1;
		GlslType type = op switch
		{
			"==" or "!=" or "<" or ">" or "<=" or ">=" or "&&" or "||" => GlslType.Bool,
			"<<" or ">>" => left.Type,
			_ => left.Type.IsScalar && !right.Type.IsScalar ? right.Type : left.Type,
		};
		return new HlslExpression($"{left.At(leftMinimum)} {op} {right.At(rightMinimum)}", precedence, type);
	}

	private static bool IsBitwise(int precedence)
	{
		return precedence is >= HlslPrecedence.BitwiseOr and <= HlslPrecedence.BitwiseAnd or HlslPrecedence.Shift;
	}

	/// <summary>
	/// A GLSL product with a matrix. Matrices are stored transposed, so <c>M * v</c> is <c>mul(v, M)</c> and the operand order of a matrix
	/// product swaps.
	/// </summary>
	private static HlslExpression MultiplyMatrix(HlslExpression left, HlslExpression right)
	{
		GlslType type;
		if (left.Type.IsMatrix && right.Type.IsMatrix)
		{
			type = GlslType.Matrix(right.Type.Columns, left.Type.Rows);
		}
		else if (left.Type.IsMatrix)
		{
			type = GlslType.Vector(GlslBaseType.Float, left.Type.Rows);
		}
		else
		{
			type = GlslType.Vector(GlslBaseType.Float, right.Type.Columns);
		}
		return HlslExpression.Primary($"mul({right.Text}, {left.Text})", type);
	}

	private HlslExpression TranslateAssignment(GlslAssignmentExpression assignment)
	{
		if (TryGetRawElement(assignment.Target, out string? rawBuffer, out GlslExpression? rawIndex))
		{
			return TranslateRawStore(assignment, rawBuffer, rawIndex);
		}
		HlslExpression target = Translate(assignment.Target);
		HlslExpression value = Translate(assignment.Value);
		if (assignment.Operator == "*=" && (target.Type.IsMatrix || value.Type.IsMatrix) && !value.Type.IsScalar)
		{
			value = MultiplyMatrix(target, value);
			return new HlslExpression($"{target.At(HlslPrecedence.Unary)} = {value.Text}", HlslPrecedence.Assignment, target.Type);
		}
		return new HlslExpression($"{target.At(HlslPrecedence.Unary)} {assignment.Operator} {value.At(HlslPrecedence.Assignment)}", HlslPrecedence.Assignment, target.Type);
	}

	private HlslExpression TranslateConditional(GlslConditionalExpression conditional)
	{
		HlslExpression condition = Translate(conditional.Condition);
		HlslExpression whenTrue = TranslateConditionalOperand(conditional.WhenTrue);
		HlslExpression whenFalse = TranslateConditionalOperand(conditional.WhenFalse);
		GlslType type = whenTrue.Type.IsScalar && !whenFalse.Type.IsScalar ? whenFalse.Type : whenTrue.Type;
		string text = $"{condition.At(HlslPrecedence.LogicalOr)} ? {whenTrue.At(HlslPrecedence.Conditional + 1)} : {whenFalse.At(HlslPrecedence.Conditional)}";
		return new HlslExpression(text, HlslPrecedence.Conditional, type);
	}

	private HlslExpression TranslateSequence(GlslSequenceExpression sequence)
	{
		List<HlslExpression> parts = sequence.Expressions.Select(Translate).ToList();
		return new HlslExpression(string.Join(", ", parts.Select(p => p.At(HlslPrecedence.Assignment))), HlslPrecedence.Sequence, parts[^1].Type);
	}

	private HlslExpression TranslateIndex(GlslIndexExpression index)
	{
		if (TryGetRawElement(index, out string? rawBuffer, out GlslExpression? rawIndex))
		{
			return HlslExpression.Primary($"{rawBuffer}.Load({TranslateRawAddress(rawIndex)})", GlslType.UInt);
		}
		if (TryGetMatrixColumns(index.Target, out string prefix, out GlslMatrixColumns? columns))
		{
			GlslType columnType = GlslType.Vector(GlslBaseType.Float, columns.Rows);
			if (TryEvaluateConstant(index.Index, out long constant))
			{
				return new HlslExpression(columns.GetColumn(prefix, constant), HlslPrecedence.Postfix, columnType);
			}
			HlslExpression dynamicIndex = Translate(index.Index);
			return new HlslExpression(columns.GetDynamicColumn(prefix, dynamicIndex.At(HlslPrecedence.Assignment)), HlslPrecedence.Postfix, columnType);
		}

		if (index.Target is GlslIdentifierExpression { Name: "gl_FragData" } && context.Find("gl_FragData") is null)
		{
			if (context.Stage != GlesShaderStage.Fragment || !TryEvaluateConstant(index.Index, out long target))
			{
				throw new GlslTranslationException("gl_FragData needs a constant index in a fragment shader.");
			}
			context.RequireEntryScope("gl_FragData");
			context.BuiltinsUsed.Add(string.Create(CultureInfo.InvariantCulture, $"gl_FragData{target}"));
			string member = target == 0 ? "target" : string.Create(CultureInfo.InvariantCulture, $"target{target}");
			return new HlslExpression($"{GlesBuiltinVariables.Output}.{member}", HlslPrecedence.Postfix, GlslType.Vector(GlslBaseType.Float, 4));
		}

		if (index.Target is GlslIdentifierExpression { Name: "gl_LastFragData" } && context.Find("gl_LastFragData") is null)
		{
			if (context.Stage != GlesShaderStage.Fragment || !TryEvaluateConstant(index.Index, out long input) || input is < 0 or > 7)
			{
				throw new GlslTranslationException("gl_LastFragData needs a constant index in a fragment shader.");
			}
			context.RequireEntryScope("gl_LastFragData");
			context.FramebufferInputs[(int)input] = GlslBaseType.Float;
			GlslType texel = GlslType.Vector(GlslBaseType.Float, 4);
			return new HlslExpression(GlesFramebufferFetch.Load((int)input, texel), HlslPrecedence.Postfix, texel);
		}

		HlslExpression array = Translate(index.Target);
		HlslExpression subscript = Translate(index.Index);
		GlslType type;
		if (array.Type.IsArray)
		{
			type = array.Type.Element;
		}
		else if (array.Type.IsMatrix)
		{
			type = GlslType.Vector(GlslBaseType.Float, array.Type.Rows);
		}
		else if (array.Type.IsVector)
		{
			type = GlslType.Scalar(array.Type.Base);
		}
		else
		{
			throw new GlslTranslationException($"Cannot index a value of type {array.Type}.");
		}
		return new HlslExpression($"{array.At(HlslPrecedence.Postfix)}[{subscript.Text}]", HlslPrecedence.Postfix, type);
	}

	/// <summary>
	/// Finds an HLSLcc column array behind an index target: a global, or a member of a struct such as an instancing array element.
	/// </summary>
	private bool TryGetMatrixColumns(GlslExpression target, out string prefix, [NotNullWhen(true)] out GlslMatrixColumns? columns)
	{
		prefix = string.Empty;
		columns = null;
		if (target is GlslIdentifierExpression identifier)
		{
			columns = context.Find(identifier.Name)?.MatrixColumns;
			return columns is not null;
		}
		if (target is GlslMemberExpression member)
		{
			HlslExpression owner = Translate(member.Target);
			if (owner.Type.Base == GlslBaseType.Struct && !owner.Type.IsArray && owner.Type.Name is not null
				&& context.Structs.TryGetValue(owner.Type.Name, out GlslStructInfo? info) && info.Find(member.Member) is { MatrixColumns: not null } field)
			{
				prefix = owner.Text.Length == 0 ? string.Empty : $"{owner.At(HlslPrecedence.Postfix)}.";
				columns = field.MatrixColumns;
				return true;
			}
		}
		return false;
	}

	private HlslExpression TranslateMember(GlslMemberExpression member)
	{
		HlslExpression target = Translate(member.Target);
		GlslType type = target.Type;
		if (type.Base == GlslBaseType.Struct && !type.IsArray)
		{
			if (type.Name is null || !context.Structs.TryGetValue(type.Name, out GlslStructInfo? info) || info.Find(member.Member) is not { } field)
			{
				throw new GlslTranslationException($"Unknown member {member.Member} of {type}.");
			}
			if (field.MatrixColumns is not null)
			{
				throw new GlslTranslationException($"The matrix column array {member.Member} is used without an index.");
			}
			// Members of a uniform block instance are plain names in HLSL: constant buffers have no instance.
			string text = target.Text.Length == 0 ? field.Hlsl : $"{target.At(HlslPrecedence.Postfix)}.{field.Hlsl}";
			string read = field.TransposeOnRead ? $"transpose({text})" : text;
			return new HlslExpression(read, field.TransposeOnRead ? HlslPrecedence.Primary : HlslPrecedence.Postfix, field.Type);
		}
		if (type.IsArray && member.Member == "length")
		{
			throw new GlslTranslationException("Array length() is not supported.");
		}
		if (!(type.IsScalar || type.IsVector))
		{
			throw new GlslTranslationException($"Cannot take .{member.Member} of {type}.");
		}
		string swizzle = TranslateSwizzle(member.Member, type.Rows);
		return new HlslExpression($"{target.At(HlslPrecedence.Postfix)}.{swizzle}", HlslPrecedence.Postfix, GlslType.Vector(type.Base, swizzle.Length));
	}

	/// <summary>
	/// Translates a swizzle: xyzw and rgba stay, stpq become xyzw.
	/// </summary>
	public static string TranslateSwizzle(string swizzle, int size)
	{
		if (swizzle.Length is < 1 or > 4)
		{
			throw new GlslTranslationException($"Invalid swizzle .{swizzle}.");
		}
		StringBuilder builder = new(swizzle.Length);
		foreach (char c in swizzle)
		{
			int component = c switch
			{
				'x' or 'r' or 's' => 0,
				'y' or 'g' or 't' => 1,
				'z' or 'b' or 'p' => 2,
				'w' or 'a' or 'q' => 3,
				_ => -1,
			};
			if (component < 0 || component >= Math.Max(size, 1))
			{
				throw new GlslTranslationException($"Invalid swizzle .{swizzle} on a {size}-component value.");
			}
			builder.Append(c switch
			{
				's' => 'x',
				't' => 'y',
				'p' => 'z',
				'q' => 'w',
				_ => c,
			});
		}
		return builder.ToString();
	}

	private HlslExpression TranslateCall(GlslCallExpression call, bool resultUsed)
	{
		if (call.IsArrayConstructor)
		{
			throw new GlslTranslationException("Array constructors are only supported as initializers.");
		}
		if (call.Callee.StartsWith('.'))
		{
			throw new GlslTranslationException($"The method {call.Callee}() is not supported.");
		}
		if (context.Functions.TryGetValue(call.Callee, out List<GlslFunctionInfo>? overloads))
		{
			List<HlslExpression> userArguments = call.Arguments.Select(Translate).ToList();
			GlslFunctionInfo function = SelectOverload(overloads, userArguments);
			return HlslExpression.Primary($"{function.HlslName}({string.Join(", ", userArguments.Select(a => a.At(HlslPrecedence.Assignment)))})", function.ReturnType);
		}
		if (GlslType.TryParseBuiltin(call.Callee, out GlslType? constructed))
		{
			return TranslateConstructor(constructed, call.Arguments.Select(Translate).ToList());
		}
		if (context.Structs.ContainsKey(call.Callee))
		{
			throw new GlslTranslationException("Struct constructors are only supported as initializers.");
		}
		if (GlslTextureCalls.IsTextureFunction(call.Callee))
		{
			return TranslateTextureCall(call);
		}
		if (GlslImageCalls.IsImageFunction(call.Callee))
		{
			if (call.Arguments.Count == 0 || call.Arguments[0] is not GlslIdentifierExpression imageName)
			{
				throw new GlslTranslationException($"{call.Callee} needs an image variable as its first argument.");
			}
			GlslSymbol image = context.Find(imageName.Name) ?? throw new GlslTranslationException($"Unknown image '{imageName.Name}'.");
			return GlslImageCalls.Translate(call.Callee, image, call.Arguments.Skip(1).Select(Translate).ToList(), context, resultUsed);
		}
		List<HlslExpression> arguments = call.Arguments.Select(Translate).ToList();
		if (GlslAtomicCalls.IsAtomicFunction(call.Callee))
		{
			if (arguments.Count < 2)
			{
				throw new GlslTranslationException($"{call.Callee} needs a memory location and a value.");
			}
			if (TryGetRawElement(call.Arguments[0], out string? rawBuffer, out GlslExpression? rawIndex))
			{
				return GlslAtomicCalls.TranslateRaw(call.Callee, rawBuffer, TranslateRawAddress(rawIndex), arguments.Skip(1).ToList(), context, resultUsed);
			}
			return GlslAtomicCalls.Translate(call.Callee, arguments[0], arguments.Skip(1).ToList(), context, resultUsed);
		}
		return GlslBuiltinCalls.Translate(call.Callee, arguments, context);
	}

	/// <summary>
	/// Translates a texture function. Its sampler is a variable or an element of a sampler array: Direct3D 11 indexes texture arrays only
	/// with literals, so an element at a computed index is selected from the samples of all elements.
	/// </summary>
	private HlslExpression TranslateTextureCall(GlslCallExpression call)
	{
		(GlslIdentifierExpression? samplerName, GlslExpression? element) = call.Arguments.Count == 0 ? (null, null) : call.Arguments[0] switch
		{
			GlslIdentifierExpression identifier => (identifier, null),
			GlslIndexExpression { Target: GlslIdentifierExpression identifier } indexed => (identifier, indexed.Index),
			_ => ((GlslIdentifierExpression?)null, (GlslExpression?)null),
		};
		if (samplerName is null)
		{
			throw new GlslTranslationException($"{call.Callee} needs a sampler variable as its first argument.");
		}
		GlslSymbol sampler = context.Find(samplerName.Name) ?? throw new GlslTranslationException($"Unknown sampler '{samplerName.Name}'.");
		List<HlslExpression> textureArguments = call.Arguments.Skip(1).Select(Translate).ToList();
		List<GlslExpression> sources = call.Arguments.Skip(1).ToList();
		if (element is null)
		{
			return textureCalls.Translate(call.Callee, sampler, textureArguments, sources);
		}
		if (TryEvaluateConstant(element, out long constant))
		{
			if (constant < 0 || constant >= sampler.Type.ArrayLength)
			{
				throw new GlslTranslationException($"The index {constant} is outside the sampler array {samplerName.Name}.");
			}
			return textureCalls.Translate(call.Callee, sampler, textureArguments, sources, constant.ToString(CultureInfo.InvariantCulture));
		}
		HlslExpression index = Translate(element);
		HlslExpression result = textureCalls.Translate(call.Callee, sampler, textureArguments, sources, (sampler.Type.ArrayLength - 1).ToString(CultureInfo.InvariantCulture));
		for (int i = sampler.Type.ArrayLength - 2; i >= 0; i--)
		{
			HlslExpression sample = textureCalls.Translate(call.Callee, sampler, textureArguments, sources, i.ToString(CultureInfo.InvariantCulture));
			string text = string.Create(CultureInfo.InvariantCulture, $"{index.At(HlslPrecedence.Relational)} == {i} ? {sample.At(HlslPrecedence.Conditional + 1)} : {result.At(HlslPrecedence.Conditional)}");
			result = new HlslExpression(text, HlslPrecedence.Conditional, sample.Type);
		}
		return result;
	}

	private static GlslFunctionInfo SelectOverload(List<GlslFunctionInfo> overloads, List<HlslExpression> arguments)
	{
		foreach (GlslFunctionInfo overload in overloads)
		{
			if (overload.Parameters.Count == arguments.Count && overload.Parameters.Zip(arguments).All(p => p.First.ToHlsl() == p.Second.Type.ToHlsl() && p.First.IsArray == p.Second.Type.IsArray))
			{
				return overload;
			}
		}
		return overloads.FirstOrDefault(o => o.Parameters.Count == arguments.Count) ?? overloads[0];
	}

	/// <summary>
	/// Translates a constructor of a scalar, vector or matrix type.
	/// </summary>
	public static HlslExpression TranslateConstructor(GlslType type, IReadOnlyList<HlslExpression> arguments)
	{
		string hlslType = type.ToHlsl();
		if (arguments.Count == 0)
		{
			throw new GlslTranslationException($"{type} constructor without arguments.");
		}
		if (type.IsScalar)
		{
			HlslExpression argument = arguments[0];
			string value = argument.Type.IsScalar ? argument.Text : $"{argument.At(HlslPrecedence.Postfix)}.x";
			if (argument.Type.IsScalar && argument.Type.Base == type.Base)
			{
				return argument;
			}
			return HlslExpression.Primary($"{hlslType}({value})", type);
		}

		if (type.IsVector)
		{
			if (arguments.Count == 1)
			{
				HlslExpression argument = arguments[0];
				if (argument.Type.IsScalar)
				{
					return new HlslExpression($"({hlslType}){argument.At(HlslPrecedence.Unary)}", HlslPrecedence.Unary, type);
				}
				if (argument.Type.IsVector)
				{
					HlslExpression source = argument;
					if (argument.Type.Rows > type.Rows)
					{
						source = new HlslExpression($"{argument.At(HlslPrecedence.Postfix)}.{"xyzw"[..type.Rows]}", HlslPrecedence.Postfix, GlslType.Vector(argument.Type.Base, type.Rows));
					}
					if (source.Type.Base == type.Base && source.Type.Rows == type.Rows)
					{
						return source;
					}
					return new HlslExpression($"({hlslType}){source.At(HlslPrecedence.Unary)}", HlslPrecedence.Unary, type);
				}
				throw new GlslTranslationException($"Cannot construct {type} from {argument.Type}.");
			}
			return HlslExpression.Primary($"{hlslType}({string.Join(", ", FitArguments(arguments, type.Rows))})", type);
		}

		if (type.IsMatrix)
		{
			if (arguments.Count == 1 && arguments[0].Type.IsScalar)
			{
				string value = arguments[0].At(HlslPrecedence.Assignment);
				List<string> parts = [];
				for (int row = 0; row < type.Columns; row++)
				{
					for (int column = 0; column < type.Rows; column++)
					{
						parts.Add(row == column ? value : "0.0");
					}
				}
				return HlslExpression.Primary($"{hlslType}({string.Join(", ", parts)})", type);
			}
			if (arguments.Count == 1 && arguments[0].Type.IsMatrix)
			{
				GlslType source = arguments[0].Type;
				if (source.Columns < type.Columns || source.Rows < type.Rows)
				{
					throw new GlslTranslationException($"Cannot construct {type} from the smaller {source}.");
				}
				if (source.Columns == type.Columns && source.Rows == type.Rows)
				{
					return arguments[0];
				}
				return new HlslExpression($"({hlslType}){arguments[0].At(HlslPrecedence.Unary)}", HlslPrecedence.Unary, type);
			}
			return HlslExpression.Primary($"{hlslType}({string.Join(", ", FitArguments(arguments, type.ComponentCount))})", type);
		}
		throw new GlslTranslationException($"Cannot construct {type}.");
	}

	/// <summary>
	/// The constructor arguments, with the last one truncated when the arguments have more components than needed (GLSL ignores them).
	/// </summary>
	private static List<string> FitArguments(IReadOnlyList<HlslExpression> arguments, int needed)
	{
		List<string> result = [];
		int count = 0;
		foreach (HlslExpression argument in arguments)
		{
			if (count >= needed)
			{
				break;
			}
			int components = argument.Type.ComponentCount;
			if (argument.Type.IsVector && count + components > needed)
			{
				result.Add($"{argument.At(HlslPrecedence.Postfix)}.{"xyzw"[..(needed - count)]}");
				count = needed;
				break;
			}
			result.Add(argument.At(HlslPrecedence.Assignment));
			count += components;
		}
		return result;
	}
}
