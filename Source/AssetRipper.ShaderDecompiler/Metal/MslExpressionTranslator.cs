using AssetRipper.ShaderDecompiler.Metal.Syntax;
using System.Globalization;

namespace AssetRipper.ShaderDecompiler.Metal;

/// <summary>
/// Translates MSL expressions to HLSL, inferring types where a rewrite depends on them.
/// </summary>
/// <remarks>
/// <para>
/// Most MSL expressions are valid HLSL. The rewrites are: math functions with other names (<c>fma</c>, <c>mix</c>,
/// <c>fract</c>, <c>dfdx</c>), <c>select</c>, <c>as_type</c>, single-scalar vector constructors (a splat in MSL, an error in
/// HLSL), texture methods (see <see cref="MslTextureMethods"/>), constant buffer members (HLSL globals) and matrices.
/// </para>
/// <para>
/// MSL matrices are column-major: <c>M[i]</c> is column i and <c>M * v</c> is the matrix product. Unity uploads matrices
/// column by column, so the HLSL matrix (column-major packing) is the same matrix: <c>M[i]</c> becomes a column swizzle,
/// <c>M * v</c> becomes <c>mul(M, v)</c> and a matrix built from columns is transposed. HLSLcc splits constant buffer
/// matrices into column arrays (<c>hlslcc_mtx4x4unity_ObjectToWorld[i]</c>); those are joined back into the original
/// <c>float4x4</c>, so Unity binds them by name.
/// </para>
/// </remarks>
internal sealed class MslExpressionTranslator
{
	private readonly MslStageContext context;
	private readonly MslTextureMethods textureMethods;
	private readonly MslLibraryFunctions libraryFunctions;

	/// <summary>
	/// Creates a translator for the stage of <paramref name="context"/>.
	/// </summary>
	public MslExpressionTranslator(MslStageContext context)
	{
		this.context = context;
		textureMethods = new MslTextureMethods(context, this);
		libraryFunctions = new MslLibraryFunctions(context);
		Atomics = new MslAtomicFunctions(context, this);
	}

	/// <summary>
	/// The translator of atomic functions.
	/// </summary>
	public MslAtomicFunctions Atomics { get; }

	/// <summary>
	/// Translates an expression to an HLSL value.
	/// </summary>
	/// <param name="expression">The expression.</param>
	/// <param name="expected">The type the value is assigned to, used for initializer lists.</param>
	public MslEmitted Translate(MslExpression expression, MslType? expected = null)
	{
		return TranslateSpecial(expression, expected).AsValue();
	}

	/// <summary>
	/// Translates an expression, keeping what it stands for when it is not a plain value.
	/// </summary>
	public MslEmitted TranslateSpecial(MslExpression expression, MslType? expected = null)
	{
		context.EnterNesting();
		MslEmitted result = expression switch
		{
			MslLiteralExpression literal => TranslateLiteral(literal),
			MslIdentifierExpression identifier => TranslateIdentifier(identifier),
			MslMemberExpression member => TranslateMember(member),
			MslIndexExpression index => TranslateIndex(index),
			MslCallExpression call => TranslateCall(call),
			MslUnaryExpression unary => TranslateUnary(unary),
			MslBinaryExpression binary => TranslateBinary(binary),
			MslAssignmentExpression assignment => TranslateAssignment(assignment),
			MslConditionalExpression conditional => TranslateConditional(conditional),
			MslCastExpression cast => TranslateCast(cast),
			MslInitializerListExpression list => TranslateInitializerList(list, expected),
			MslCommaExpression comma => MslEmitted.Value(string.Join(", ", comma.Expressions.Select(e => Translate(e).Wrap(MslPrecedence.Assignment))), MslType.Unknown, MslPrecedence.Comma),
			_ => Unsupported(expression.GetType().Name),
		};
		context.LeaveNesting();
		return result;
	}

	private MslEmitted Unsupported(string construct)
	{
		context.ReportUnsupported(construct);
		return MslEmitted.Value($"0 /* unsupported: {construct} */", MslType.Unknown, MslPrecedence.Primary);
	}

	private static MslEmitted TranslateLiteral(MslLiteralExpression literal)
	{
		MslConstant? value = MslConstantFolder.ParseLiteral(literal.Text);
		MslType type = value is { } constant ? MslType.CreateScalar(constant.Scalar) : MslType.Unknown;
		return MslEmitted.Value(literal.Text, type, MslPrecedence.Primary);
	}

	private MslEmitted TranslateIdentifier(MslIdentifierExpression identifier)
	{
		string name = identifier.Name;
		if (context.TryGetLocal(name, out MslLocal? local))
		{
			return MslEmitted.Value(local.Name, local.Type, MslPrecedence.Primary);
		}
		if (context.Buffers.TryGetValue(name, out MslBufferBinding? buffer))
		{
			MslType structType = MslType.CreateStruct(buffer.StructName);
			return buffer.Kind switch
			{
				MslBufferKind.StructArray => MslEmitted.Special(MslValueKind.StructArrayBuffer, buffer.ArrayName, structType),
				MslBufferKind.StructuredBuffer or MslBufferKind.RawBuffer when buffer.ArrayName.Length > 0
					=> new MslEmitted(buffer.Name, structType, MslPrecedence.Primary, MslValueKind.RuntimeArrayBuffer, string.Empty, 0, -1, string.Empty, buffer.ArrayName),
				MslBufferKind.StructuredBuffer => MslEmitted.Value(buffer.Name, MslType.CreateArray(structType, 0), MslPrecedence.Primary),
				MslBufferKind.RawBuffer => MslEmitted.Special(MslValueKind.RawBuffer, buffer.Name, buffer.Element ?? MslType.UInt),
				_ => MslEmitted.Special(MslValueKind.ConstantBuffer, buffer.Name, structType),
			};
		}
		if (context.Textures.TryGetValue(name, out MslType? texture))
		{
			return MslEmitted.Special(MslValueKind.Texture, name, texture);
		}
		if (context.Samplers.TryGetValue(name, out MslSamplerBinding? sampler))
		{
			return MslEmitted.Value(sampler.Name, MslType.Sampler, MslPrecedence.Primary);
		}
		if (context.Constants.TryEvaluate(identifier) is { } constant)
		{
			return MslEmitted.Value(constant.ToHlsl(), MslType.CreateScalar(constant.Scalar), MslPrecedence.Primary);
		}
		if (context.GlobalVariables.TryGetValue(name, out MslDeclarationStatement? global))
		{
			MslDeclarator declarator = global.Declarators.First(d => string.Equals(d.Name, name, StringComparison.Ordinal));
			MslType type = context.GetDeclaredType(global.Type, declarator);
			context.RequestConstant(name, () => DeclareConstant(global.Type, declarator));
			return MslEmitted.Value(MslStageContext.GetSafeName(name), type, MslPrecedence.Primary);
		}
		context.ReportUnsupported($"identifier {name}");
		return MslEmitted.Value(name, MslType.Unknown, MslPrecedence.Primary);
	}

	private List<string> DeclareConstant(MslTypeReference reference, MslDeclarator declarator)
	{
		MslType type = context.GetDeclaredType(reference, declarator);
		MslType element = type;
		string dimensions = string.Empty;
		while (element.Kind == MslTypeKind.Array && element.Element is not null)
		{
			dimensions += $"[{element.ArrayLength.ToString(CultureInfo.InvariantCulture)}]";
			element = element.Element;
		}
		string initializer = declarator.Initializer is null ? string.Empty : $" = {Translate(declarator.Initializer, type).Text}";
		return [$"static const {context.GetHlslTypeName(element)} {MslStageContext.GetSafeName(declarator.Name)}{dimensions}{initializer};"];
	}

	private MslEmitted TranslateMember(MslMemberExpression member)
	{
		MslEmitted target = TranslateSpecial(member.Target);
		switch (target.Kind)
		{
			case MslValueKind.ConstantBuffer:
				return TranslateStructMember(target, member.Member, string.Empty);
			case MslValueKind.RuntimeArrayBuffer when string.Equals(member.Member, target.Method, StringComparison.Ordinal):
				return TranslateRuntimeArray(target);
			case MslValueKind.Texture:
				return new MslEmitted(target.Text, target.Type, MslPrecedence.Primary, MslValueKind.Method, string.Empty, 0, -1, string.Empty, member.Member);
			case MslValueKind.MatrixColumn:
				if (!TryGetSwizzle(member.Member, out List<int>? components))
				{
					return Unsupported($"member {member.Member} of a matrix column");
				}
				MslType vector = MslType.CreateVector(target.Type.Scalar, components.Count);
				return target.Column >= 0
					? MslEmitted.Value($"{target.MatrixText}.{MslEmitted.GetColumnSwizzle(target.Column, components)}", vector, MslPrecedence.Postfix)
					: MslEmitted.Value($"{target.AsValue().Text}.{member.Member}", vector, MslPrecedence.Postfix);
			case MslValueKind.Value:
			case MslValueKind.TransposedMatrix:
				if (member.IsArrow)
				{
					return Unsupported("pointer member access");
				}
				if (target.Type.Kind == MslTypeKind.Struct)
				{
					return TranslateStructMember(target, member.Member, target.Wrap(MslPrecedence.Postfix) + ".");
				}
				MslType swizzled = target.Type;
				if (TryGetSwizzle(member.Member, out List<int>? swizzle) && target.Type.Scalar != MslScalarType.Unknown)
				{
					swizzled = MslType.CreateVector(target.Type.Scalar, swizzle.Count);
				}
				else if (target.Type.Kind != MslTypeKind.Unknown)
				{
					swizzled = MslType.Unknown;
				}
				return MslEmitted.Value($"{target.Wrap(MslPrecedence.Postfix)}.{member.Member}", swizzled, MslPrecedence.Postfix);
			default:
				return Unsupported($"member {member.Member} of {target.Kind}");
		}
	}

	/// <summary>
	/// Translates <c>_Buffer._m0</c>, the runtime array of a device buffer SPIRV-Cross wraps in a struct: the buffer itself.
	/// </summary>
	private MslEmitted TranslateRuntimeArray(MslEmitted target)
	{
		MslBufferBinding? buffer = context.Buffers.Values.FirstOrDefault(b => string.Equals(b.Name, target.Text, StringComparison.Ordinal));
		if (buffer is null)
		{
			return Unsupported($"member {target.Method} of {target.Text}");
		}
		MslType element = buffer.Element ?? MslType.Unknown;
		return buffer.Kind == MslBufferKind.RawBuffer
			? MslEmitted.Special(MslValueKind.RawBuffer, buffer.Name, element)
			: MslEmitted.Value(buffer.Name, MslType.CreateArray(element, 0), MslPrecedence.Primary);
	}

	private MslEmitted TranslateStructMember(MslEmitted target, string member, string prefix)
	{
		if (!context.TryGetMember(target.Type.Name, member, out MslTypeReference? reference, out MslDeclarator? declarator))
		{
			context.ReportUnsupported($"member {member} of {target.Type.Name}");
			return MslEmitted.Value(prefix + member, MslType.Unknown, MslPrecedence.Postfix);
		}
		MslType type = context.GetDeclaredType(reference, declarator);
		if (MslStageContext.TryGetSplitMatrixName(member, out string? matrixName) && type.Kind == MslTypeKind.Array && type.Element is { Kind: MslTypeKind.Vector } column)
		{
			int matrices = type.ArrayLength / Math.Max(column.Columns, 1);
			MslType matrix = MslType.CreateMatrix(column.Scalar, column.Columns, column.Columns);
			return new MslEmitted(prefix + matrixName, matrix, MslPrecedence.Postfix, MslValueKind.SplitMatrix, prefix + matrixName, matrices > 1 ? matrices : 0, -1, string.Empty, string.Empty);
		}
		return MslEmitted.Value(prefix + MslStageContext.GetSafeName(member), type, prefix.Length > 0 ? MslPrecedence.Postfix : MslPrecedence.Primary);
	}

	/// <summary>
	/// Reads a swizzle such as <c>xyz</c> or <c>rgba</c> as component indices.
	/// </summary>
	public static bool TryGetSwizzle(string text, [NotNullWhen(true)] out List<int>? components)
	{
		components = null;
		if (text.Length is 0 or > 4)
		{
			return false;
		}
		List<int> result = new(text.Length);
		foreach (char c in text)
		{
			int index = c switch
			{
				'x' or 'r' => 0,
				'y' or 'g' => 1,
				'z' or 'b' => 2,
				'w' or 'a' => 3,
				_ => -1,
			};
			if (index < 0)
			{
				return false;
			}
			result.Add(index);
		}
		components = result;
		return true;
	}

	private MslEmitted TranslateIndex(MslIndexExpression index)
	{
		MslEmitted target = TranslateSpecial(index.Target);
		switch (target.Kind)
		{
			case MslValueKind.SplitMatrix:
				return TranslateSplitMatrixColumn(target, index.Index);
			case MslValueKind.StructArrayBuffer:
				return MslEmitted.Value($"{target.Text}[{Translate(index.Index).Text}]", target.Type, MslPrecedence.Postfix);
			case MslValueKind.RawBuffer:
				{
					// Raw buffers are indexed by word in MSL and addressed by byte in HLSL.
					string address = GetKernelRawAddress(index.Index) ?? $"{Translate(index.Index).Wrap(MslPrecedence.Multiplicative)} * 4";
					return new MslEmitted(string.Empty, target.Type, MslPrecedence.Postfix, MslValueKind.RawBufferElement, target.Text, 0, -1, address, string.Empty);
				}
			case MslValueKind.MatrixColumn:
				{
					// M[column][row] in MSL is M[row][column] in HLSL.
					string column = target.Column >= 0 ? target.Column.ToString(CultureInfo.InvariantCulture) : target.ColumnText;
					return MslEmitted.Value($"{target.MatrixText}[{Translate(index.Index).Text}][{column}]", MslType.CreateScalar(target.Type.Scalar), MslPrecedence.Postfix);
				}
			case MslValueKind.Value:
			case MslValueKind.TransposedMatrix:
				break;
			default:
				return Unsupported($"index into {target.Kind}");
		}

		MslEmitted indexValue = Translate(index.Index);
		string text = $"{target.Wrap(MslPrecedence.Postfix)}[{indexValue.Text}]";
		switch (target.Type.Kind)
		{
			case MslTypeKind.Matrix:
				{
					MslType column = MslType.CreateVector(target.Type.Scalar, target.Type.Rows);
					int constantColumn = context.Constants.TryEvaluate(index.Index) is { } value ? (int)value.Integer : -1;
					return new MslEmitted(text, column, MslPrecedence.Postfix, MslValueKind.MatrixColumn, target.Wrap(MslPrecedence.Postfix), 0, constantColumn, indexValue.Text, string.Empty);
				}
			case MslTypeKind.Array:
				return MslEmitted.Value(text, target.Type.Element ?? MslType.Unknown, MslPrecedence.Postfix);
			case MslTypeKind.Vector:
				return MslEmitted.Value(text, MslType.CreateScalar(target.Type.Scalar), MslPrecedence.Postfix);
			default:
				return MslEmitted.Value(text, MslType.Unknown, MslPrecedence.Postfix);
		}
	}

	/// <summary>
	/// Translates <c>hlslcc_mtx4x4Name[index]</c>, which reads one column of a matrix or of a matrix array.
	/// </summary>
	/// <remarks>
	/// HLSLcc indexes the column registers: column <c>i</c> of matrix <c>m</c> is element <c>m * 4 + i</c>. A dynamic index is
	/// written as <c>base + i</c> where <c>base</c> is a multiple of 4 (it comes from <c>matrix index &lt;&lt; 2</c>), so the
	/// matrix is <c>Name[base / 4]</c> and the column the constant <c>i</c>, as the original code had it.
	/// </remarks>
	private MslEmitted TranslateSplitMatrixColumn(MslEmitted matrix, MslExpression index)
	{
		int columns = matrix.Type.Columns;
		MslType columnType = MslType.CreateVector(matrix.Type.Scalar, matrix.Type.Rows);
		(MslExpression? dynamicPart, int constantPart) = SplitIndex(index);
		if (dynamicPart is null)
		{
			string selected = matrix.MatrixCount > 0
				? $"{matrix.MatrixText}[{(constantPart / columns).ToString(CultureInfo.InvariantCulture)}]"
				: matrix.MatrixText;
			return new MslEmitted(selected, columnType, MslPrecedence.Postfix, MslValueKind.MatrixColumn, selected, 0, constantPart % columns, string.Empty, string.Empty);
		}
		if (matrix.MatrixCount == 0)
		{
			string dynamicIndex = Translate(index).Text;
			return new MslEmitted(matrix.MatrixText, columnType, MslPrecedence.Postfix, MslValueKind.MatrixColumn, matrix.MatrixText, 0, -1, dynamicIndex, string.Empty);
		}
		string baseIndex = $"{Translate(dynamicPart).Wrap(MslPrecedence.Multiplicative)} / {columns.ToString(CultureInfo.InvariantCulture)}";
		int matrixOffset = constantPart / columns;
		string element = matrixOffset == 0 ? baseIndex : $"{baseIndex} + {matrixOffset.ToString(CultureInfo.InvariantCulture)}";
		string selectedMatrix = $"{matrix.MatrixText}[{element}]";
		return new MslEmitted(selectedMatrix, columnType, MslPrecedence.Postfix, MslValueKind.MatrixColumn, selectedMatrix, 0, constantPart % columns, string.Empty, string.Empty);
	}

	/// <summary>
	/// The byte address a word index of a raw buffer in a compute kernel was computed from: HLSLcc reads the words of a DXBC raw
	/// access at byte address <c>a</c> as <c>buf[(a &gt;&gt; 2) + k]</c>, which is the word at <c>a + 4k</c>, since raw accesses ignore
	/// the two low bits of the address.
	/// </summary>
	/// <returns>The byte address, or null when the index has another form or the program is not a kernel.</returns>
	private string? GetKernelRawAddress(MslExpression index)
	{
		if (!context.IsKernel)
		{
			return null;
		}
		(MslExpression? dynamicPart, int constantPart) = SplitIndex(index);
		if (dynamicPart is not MslBinaryExpression { Operator: ">>" } shift || context.Constants.TryEvaluate(shift.Right) is not { Integer: 2 } || constantPart is < 0 or > 0xFFFF)
		{
			return null;
		}
		string address = $"uint({Translate(shift.Left).Text})";
		return constantPart == 0 ? address : string.Create(CultureInfo.InvariantCulture, $"{address} + {constantPart * 4}u");
	}

	private (MslExpression? Dynamic, int Constant) SplitIndex(MslExpression index)
	{
		if (context.Constants.TryEvaluate(index) is { } value)
		{
			return (null, (int)value.Integer);
		}
		if (index is MslBinaryExpression { Operator: "+" } sum)
		{
			if (context.Constants.TryEvaluate(sum.Right) is { } right)
			{
				return (sum.Left, (int)right.Integer);
			}
			if (context.Constants.TryEvaluate(sum.Left) is { } left)
			{
				return (sum.Right, (int)left.Integer);
			}
		}
		return (index, 0);
	}

	private MslEmitted TranslateCall(MslCallExpression call)
	{
		if (call.Callee is MslMemberExpression memberCallee)
		{
			if (MslInterpolationFunctions.IsMethod(memberCallee.Member))
			{
				return MslInterpolationFunctions.TranslateMethod(context, this, memberCallee, call.Arguments);
			}
			MslEmitted target = TranslateSpecial(memberCallee);
			if (target.Kind == MslValueKind.Method)
			{
				return textureMethods.Translate(target, call.Arguments);
			}
			return Unsupported($"method {memberCallee.Member}");
		}
		if (call.FunctionName is not { } name)
		{
			return Unsupported("call of an expression");
		}

		if (call.TemplateArguments.Count == 1 && name is "as_type" or "static_cast" or "reinterpret_cast" && call.Arguments.Count == 1)
		{
			return TranslateConversion(name, context.ResolveType(call.TemplateArguments[0]), call.Arguments[0]);
		}
		if (context.Aliases.TryGetValue(name, out MslType? aliased) && aliased.IsNumeric)
		{
			return TranslateConstructor(aliased, call.Arguments);
		}
		if (MslTypeNames.TryParseNumeric(name, out MslType constructed))
		{
			return TranslateConstructor(constructed, call.Arguments);
		}
		if (name is "spvUnsafeArray" or "array" && call.Arguments.Count == 1 && call.Arguments[0] is MslInitializerListExpression elements)
		{
			// SPIRV-Cross builds array values as spvUnsafeArray<T, N>({ ... }); HLSL takes the initializer list itself.
			MslType arrayType = call.TemplateArguments.Count == 2 ? context.ResolveType(new MslTypeReference(name, call.TemplateArguments, string.Empty, false, 0, false)) : MslType.Unknown;
			return TranslateInitializerList(elements, arrayType);
		}
		if (MslAtomicFunctions.IsAtomicFunction(MslBuiltinFunctions.StripMathNamespace(name)))
		{
			return Atomics.Translate(MslBuiltinFunctions.StripMathNamespace(name), call.Arguments);
		}
		if (MslInterpolationFunctions.IsFunction(name))
		{
			return MslInterpolationFunctions.TranslateFunction(context, this, name, call.Arguments);
		}

		if (name is "threadgroup_barrier" or "simdgroup_barrier")
		{
			return MslLibraryFunctions.TranslateBarrier(context, call.Arguments);
		}
		List<MslEmitted> arguments = call.Arguments.Select(a => Translate(a)).ToList();
		string plainName = MslBuiltinFunctions.StripMathNamespace(name);
		switch (plainName)
		{
			case "select" when arguments.Count == 3:
				return MslEmitted.Value(
					$"{arguments[2].Wrap(MslPrecedence.LogicalOr)} ? {arguments[1].Wrap(MslPrecedence.Assignment)} : {arguments[0].Wrap(MslPrecedence.Conditional)}",
					arguments[0].Type.Kind != MslTypeKind.Unknown ? arguments[0].Type : arguments[1].Type,
					MslPrecedence.Conditional);
			case "min3" or "max3" when arguments.Count == 3:
				{
					string function = plainName[..3];
					return MslEmitted.Value($"{function}({function}({Join(arguments[0], arguments[1])}), {arguments[2].Wrap(MslPrecedence.Assignment)})", arguments[0].Type, MslPrecedence.Primary);
				}
			case "median3" when arguments.Count == 3:
				{
					string ab = Join(arguments[0], arguments[1]);
					return MslEmitted.Value($"max(min({ab}), min(max({ab}), {arguments[2].Wrap(MslPrecedence.Assignment)}))", arguments[0].Type, MslPrecedence.Primary);
				}
			case "divide" when arguments.Count == 2:
				return MslEmitted.Value($"{arguments[0].Wrap(MslPrecedence.Multiplicative)} / {arguments[1].Wrap(MslPrecedence.Unary)}", arguments[0].Type, MslPrecedence.Multiplicative);
			case "exp10" when arguments.Count == 1:
				return MslEmitted.Value($"pow(10.0, {arguments[0].Wrap(MslPrecedence.Assignment)})", arguments[0].Type, MslPrecedence.Primary);
			case "copysign" when arguments.Count == 2:
				return MslEmitted.Value($"abs({arguments[0].Text}) * sign({arguments[1].Text})", arguments[0].Type, MslPrecedence.Multiplicative);
			case "discard_fragment":
				return Unsupported("discard_fragment inside an expression");
		}
		if (libraryFunctions.TryTranslate(plainName, call.Arguments, arguments, out MslEmitted? library))
		{
			return library;
		}
		if (MslBuiltinFunctions.TryGet(name, out MslBuiltinFunction? builtin))
		{
			if (builtin.RequiresShaderModel5)
			{
				context.RequiresShaderModel5 = true;
			}
			MslType returnType = MslBuiltinFunctions.GetReturnType(builtin, arguments.Select(a => a.Type).ToList());
			return MslEmitted.Value($"{builtin.HlslName}({string.Join(", ", arguments.Select(a => a.Wrap(MslPrecedence.Assignment)))})", returnType, MslPrecedence.Primary);
		}
		if (context.Functions.ContainsKey(name))
		{
			if (context.Helpers.Request(name, arguments.Select(a => a.Type).ToList(), out string hlslName, out MslType returnType))
			{
				return MslEmitted.Value($"{hlslName}({string.Join(", ", arguments.Select(a => a.Wrap(MslPrecedence.Assignment)))})", returnType, MslPrecedence.Primary);
			}
			return Unsupported($"function {name}");
		}
		context.ReportUnsupported($"function {name}");
		return MslEmitted.Value($"{name}({string.Join(", ", arguments.Select(a => a.Wrap(MslPrecedence.Assignment)))})", MslType.Unknown, MslPrecedence.Primary);
	}

	private static string Join(MslEmitted first, MslEmitted second)
	{
		return $"{first.Wrap(MslPrecedence.Assignment)}, {second.Wrap(MslPrecedence.Assignment)}";
	}

	private MslEmitted TranslateConversion(string name, MslType type, MslExpression argument)
	{
		MslEmitted value = Translate(argument);
		if (!type.IsNumeric)
		{
			return Unsupported($"{name}<{type}>");
		}
		if (name == "as_type" && libraryFunctions.TryTranslateHalfConversion(type, value) is { } halves)
		{
			return halves;
		}
		string hlslType = type.GetHlslName();
		if (name != "as_type")
		{
			return MslEmitted.Value($"({hlslType}){value.Wrap(MslPrecedence.Unary)}", type, MslPrecedence.Unary);
		}
		string? function = type.Scalar switch
		{
			MslScalarType.Float => "asfloat",
			MslScalarType.Int => "asint",
			MslScalarType.UInt => "asuint",
			_ => null,
		};
		if (function is null)
		{
			return Unsupported($"as_type<{type}>");
		}
		// asfloat and friends keep the shape of their argument; MSL requires the shapes to match.
		return MslEmitted.Value($"{function}({value.Text})", type, MslPrecedence.Primary);
	}

	private MslEmitted TranslateConstructor(MslType type, IReadOnlyList<MslExpression> argumentExpressions)
	{
		List<MslEmitted> arguments = argumentExpressions.Select(a => Translate(a)).ToList();
		string hlslType = type.GetHlslName();
		string list = string.Join(", ", arguments.Select(a => a.Wrap(MslPrecedence.Assignment)));
		switch (type.Kind)
		{
			case MslTypeKind.Matrix:
				if (arguments.Count == 1 && arguments[0].Type.Kind == MslTypeKind.Matrix)
				{
					return MslEmitted.Value($"({hlslType}){arguments[0].Wrap(MslPrecedence.Unary)}", type, MslPrecedence.Unary);
				}
				if (arguments.Count == 1)
				{
					return TranslateDiagonal(type, arguments[0]);
				}
				{
					// The arguments are columns (or scalars in column order); HLSL constructors take rows, so build the transpose and transpose it.
					string inner = $"{MslType.CreateMatrix(type.Scalar, type.Rows, type.Columns).GetHlslName()}({list})";
					return new MslEmitted($"transpose({inner})", type, MslPrecedence.Primary, MslValueKind.TransposedMatrix, inner, 0, -1, string.Empty, string.Empty);
				}
			case MslTypeKind.Vector:
				if (arguments.Count == 1)
				{
					MslType argumentType = arguments[0].Type;
					if (argumentType.Kind == MslTypeKind.Vector && argumentType.Columns == type.Columns)
					{
						return MslEmitted.Value($"{hlslType}({arguments[0].Text})", type, MslPrecedence.Primary);
					}
					// A single scalar fills every component in MSL; HLSL needs a cast for that.
					return MslEmitted.Value($"({hlslType}){arguments[0].Wrap(MslPrecedence.Unary)}", type, MslPrecedence.Unary);
				}
				return MslEmitted.Value($"{hlslType}({list})", type, MslPrecedence.Primary);
			default:
				if (arguments.Count == 0)
				{
					return MslEmitted.Value($"({hlslType})0", type, MslPrecedence.Unary);
				}
				return MslEmitted.Value($"{hlslType}({list})", type, MslPrecedence.Primary);
		}
	}

	private static MslEmitted TranslateDiagonal(MslType type, MslEmitted value)
	{
		List<string> elements = [];
		for (int row = 0; row < type.Rows; row++)
		{
			for (int column = 0; column < type.Columns; column++)
			{
				elements.Add(row == column ? value.Wrap(MslPrecedence.Assignment) : "0");
			}
		}
		return MslEmitted.Value($"{type.GetHlslName()}({string.Join(", ", elements)})", type, MslPrecedence.Primary);
	}

	private MslEmitted TranslateUnary(MslUnaryExpression unary)
	{
		if (unary.Operator is "*" or "&")
		{
			return Unsupported(unary.Operator == "*" ? "pointer dereference" : "address-of");
		}
		MslEmitted operand = Translate(unary.Operand);
		if (unary.IsPostfix)
		{
			return MslEmitted.Value($"{operand.Wrap(MslPrecedence.Postfix)}{unary.Operator}", operand.Type, MslPrecedence.Postfix);
		}
		string text = operand.Wrap(MslPrecedence.Unary);
		if (text.Length > 0 && text[0] is '-' or '+' && unary.Operator is "-" or "+" or "--" or "++")
		{
			text = $"({text})";
		}
		MslType type = unary.Operator == "!" ? (operand.Type.IsNumeric ? operand.Type.WithScalar(MslScalarType.Bool) : MslType.Bool) : operand.Type;
		return MslEmitted.Value($"{unary.Operator}{text}", type, MslPrecedence.Unary);
	}

	private MslEmitted TranslateBinary(MslBinaryExpression binary)
	{
		MslEmitted left = Translate(binary.Left);
		MslEmitted right = binary.Operator is "&&" or "||" ? TranslateConditionalOperand(binary.Right) : Translate(binary.Right);
		if (binary.Operator == "*" && IsMatrixProduct(left.Type, right.Type))
		{
			return TranslateMatrixProduct(left, right);
		}
		int precedence = MslPrecedence.OfBinary(binary.Operator);
		MslType type = binary.Operator switch
		{
			"==" or "!=" or "<" or ">" or "<=" or ">=" or "&&" or "||" => Combine(left.Type, right.Type).WithScalar(MslScalarType.Bool),
			"<<" or ">>" => left.Type.Kind == MslTypeKind.Scalar && right.Type.Kind == MslTypeKind.Vector ? right.Type.WithScalar(left.Type.Scalar) : left.Type,
			_ => Combine(left.Type, right.Type),
		};
		if (type.Kind == MslTypeKind.Unknown && binary.Operator is "==" or "!=" or "<" or ">" or "<=" or ">=" or "&&" or "||")
		{
			type = MslType.Bool;
		}
		string leftText = WrapOperand(left, precedence, false);
		string rightText = WrapOperand(right, precedence, true);
		if (binary.Operator is "+" or "-" && rightText.StartsWith('-'))
		{
			// "a + (-b)" reads better than "a + -b" and never becomes "a--b".
			rightText = $"({rightText})";
		}
		return MslEmitted.Value($"{leftText} {binary.Operator} {rightText}", type, precedence);
	}

	/// <summary>
	/// An operand of a binary operator. Besides the parentheses precedence needs, operands of bitwise, shift and logical
	/// operators that use another operator are parenthesized, as C compilers suggest, since few readers know those levels.
	/// </summary>
	private static string WrapOperand(MslEmitted operand, int precedence, bool isRight)
	{
		int minimum = isRight ? precedence + 1 : precedence;
		bool clarify = precedence is >= MslPrecedence.LogicalOr and <= MslPrecedence.BitwiseAnd or MslPrecedence.Shift
			&& operand.AsValue().Precedence < MslPrecedence.Unary
			&& operand.AsValue().Precedence != precedence;
		return clarify ? $"({operand.AsValue().Text})" : operand.Wrap(minimum);
	}

	/// <summary>
	/// The type of an arithmetic result: the vector or matrix shape wins over a scalar, float over integers.
	/// </summary>
	private static MslType Combine(MslType left, MslType right)
	{
		if (left.Kind == MslTypeKind.Unknown)
		{
			return right.IsNumeric ? right : MslType.Unknown;
		}
		if (right.Kind == MslTypeKind.Unknown || !right.IsNumeric)
		{
			return left;
		}
		MslType shape = left.Kind == MslTypeKind.Scalar && right.Kind != MslTypeKind.Scalar ? right : left;
		MslScalarType scalar = left.Scalar;
		if (right.Scalar == MslScalarType.Float || (right.Scalar == MslScalarType.Half && scalar != MslScalarType.Float))
		{
			scalar = left.Scalar is MslScalarType.Float or MslScalarType.Half ? left.Scalar : right.Scalar;
		}
		return shape.WithScalar(scalar);
	}

	private static bool IsMatrixProduct(MslType left, MslType right)
	{
		return (left.Kind == MslTypeKind.Matrix && right.Kind is MslTypeKind.Vector or MslTypeKind.Matrix)
			|| (left.Kind == MslTypeKind.Vector && right.Kind == MslTypeKind.Matrix);
	}

	private static MslEmitted TranslateMatrixProduct(MslEmitted left, MslEmitted right)
	{
		MslType type;
		if (left.Type.Kind == MslTypeKind.Matrix && right.Type.Kind == MslTypeKind.Vector)
		{
			type = MslType.CreateVector(left.Type.Scalar, left.Type.Rows);
		}
		else if (left.Type.Kind == MslTypeKind.Vector)
		{
			type = MslType.CreateVector(right.Type.Scalar, right.Type.Columns);
		}
		else
		{
			type = MslType.CreateMatrix(left.Type.Scalar, right.Type.Columns, left.Type.Rows);
		}

		// mul(transpose(X), v) is mul(v, X), which avoids the transpose of a matrix built from columns.
		if (left.Kind == MslValueKind.TransposedMatrix && right.Type.Kind == MslTypeKind.Vector)
		{
			return MslEmitted.Value($"mul({right.Text}, {left.MatrixText})", type, MslPrecedence.Primary);
		}
		if (right.Kind == MslValueKind.TransposedMatrix && left.Type.Kind == MslTypeKind.Vector)
		{
			return MslEmitted.Value($"mul({right.MatrixText}, {left.Text})", type, MslPrecedence.Primary);
		}
		return MslEmitted.Value($"mul({left.Wrap(MslPrecedence.Assignment)}, {right.Wrap(MslPrecedence.Assignment)})", type, MslPrecedence.Primary);
	}

	private MslEmitted TranslateAssignment(MslAssignmentExpression assignment)
	{
		MslEmitted special = TranslateSpecial(assignment.Target);
		if (special.Kind == MslValueKind.RawBufferElement)
		{
			return TranslateRawStore(special, assignment);
		}
		MslEmitted target = special.AsValue();
		MslEmitted value = Translate(assignment.Value, target.Type);
		if (assignment.Operator == "*=" && IsMatrixProduct(target.Type, value.Type))
		{
			MslEmitted product = TranslateMatrixProduct(target, value);
			return MslEmitted.Value($"{target.Wrap(MslPrecedence.Unary)} = {product.Text}", target.Type, MslPrecedence.Assignment);
		}
		return MslEmitted.Value($"{target.Wrap(MslPrecedence.Unary)} {assignment.Operator} {value.Wrap(MslPrecedence.Assignment)}", target.Type, MslPrecedence.Assignment);
	}

	/// <summary>
	/// Translates an assignment to a word of a raw buffer into a <c>Store</c>.
	/// </summary>
	private MslEmitted TranslateRawStore(MslEmitted target, MslAssignmentExpression assignment)
	{
		MslEmitted value = Translate(assignment.Value, target.Type);
		string stored = value.Wrap(MslPrecedence.Assignment);
		if (assignment.Operator != "=")
		{
			string op = assignment.Operator[..^1];
			stored = $"{target.AsValue().Wrap(MslPrecedence.OfBinary(op))} {op} {value.Wrap(MslPrecedence.OfBinary(op) + 1)}";
		}
		if (value.Type.Scalar is MslScalarType.Float or MslScalarType.Half || target.Type.Scalar == MslScalarType.Float)
		{
			stored = $"asuint({stored})";
		}
		return MslEmitted.Value($"{target.MatrixText}.Store({target.ColumnText}, {stored})", MslType.Void, MslPrecedence.Postfix);
	}

	private MslEmitted TranslateConditional(MslConditionalExpression conditional)
	{
		MslEmitted condition = Translate(conditional.Condition);
		MslEmitted whenTrue = TranslateConditionalOperand(conditional.WhenTrue);
		MslEmitted whenFalse = TranslateConditionalOperand(conditional.WhenFalse);
		MslType type = whenTrue.Type.Kind != MslTypeKind.Unknown ? Combine(whenTrue.Type, whenFalse.Type) : whenFalse.Type;
		return MslEmitted.Value(
			$"{condition.Wrap(MslPrecedence.LogicalOr)} ? {whenTrue.Wrap(MslPrecedence.Assignment)} : {whenFalse.Wrap(MslPrecedence.Conditional)}",
			type,
			MslPrecedence.Conditional);
	}

	/// <summary>
	/// Translates an operand MSL evaluates only conditionally (see <see cref="MslStageContext.ConditionalOperandDepth"/>).
	/// </summary>
	private MslEmitted TranslateConditionalOperand(MslExpression operand)
	{
		context.ConditionalOperandDepth++;
		try
		{
			return Translate(operand);
		}
		finally
		{
			context.ConditionalOperandDepth--;
		}
	}

	private MslEmitted TranslateCast(MslCastExpression cast)
	{
		MslType type = context.ResolveType(cast.Type);
		if (!type.IsNumeric || cast.Type.PointerDepth > 0)
		{
			return Unsupported($"cast to {cast.Type}");
		}
		MslEmitted operand = Translate(cast.Operand);
		return MslEmitted.Value($"({type.GetHlslName()}){operand.Wrap(MslPrecedence.Unary)}", type, MslPrecedence.Unary);
	}

	private MslEmitted TranslateInitializerList(MslInitializerListExpression list, MslType? expected)
	{
		if (list.Elements.Count == 0)
		{
			if (expected is not null && (expected.IsNumeric || expected.Kind == MslTypeKind.Struct))
			{
				return MslEmitted.Value($"({context.GetHlslTypeName(expected)})0", expected, MslPrecedence.Unary);
			}
			return Unsupported("empty initializer list");
		}
		MslType? element = expected?.Kind == MslTypeKind.Array ? expected.Element : null;
		string elements = string.Join(", ", list.Elements.Select(e => Translate(e, element).Wrap(MslPrecedence.Assignment)));
		return MslEmitted.Value($"{{ {elements} }}", expected ?? MslType.Unknown, MslPrecedence.Primary);
	}
}
