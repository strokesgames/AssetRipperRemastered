namespace AssetRipper.ShaderDecompiler.Gles;

/// <summary>
/// Translates calls to GLSL built-in functions other than texture functions.
/// </summary>
/// <remarks>
/// Most functions keep their name. Renamed ones follow HLSL (fract to frac, inversesqrt to rsqrt, mix to lerp, dFdx to ddx).
/// Functions with different semantics get helpers from <see cref="GlesHelperFunctions"/>: GLSL mod floors where HLSL fmod truncates,
/// and HLSL has no bitfield extract or insert. Vector comparisons (lessThan and so on) become operators, which compare per
/// component in HLSL.
/// </remarks>
internal static class GlslBuiltinCalls
{
	/// <summary>
	/// Translates a call to the built-in <paramref name="name"/>.
	/// </summary>
	/// <exception cref="GlslTranslationException">The function is unknown or has no HLSL translation.</exception>
	public static HlslExpression Translate(string name, IReadOnlyList<HlslExpression> arguments, GlesTranslationContext context)
	{
		switch (name)
		{
			case "radians":
			case "degrees":
			case "sin":
			case "cos":
			case "tan":
			case "asin":
			case "acos":
			case "sinh":
			case "cosh":
			case "tanh":
			case "exp":
			case "log":
			case "exp2":
			case "log2":
			case "sqrt":
			case "abs":
			case "floor":
			case "trunc":
			case "ceil":
			case "normalize":
			case "fwidth":
			case "sign":
				return Call(name, arguments, Widest(arguments), 1);
			case "pow":
			case "min":
			case "max":
			case "reflect":
			case "ldexp":
				return Call(name, arguments, Widest(arguments), 2);
			case "clamp":
			case "smoothstep":
			case "faceforward":
				return Call(name, arguments, Widest(arguments), 3);
			case "step":
				return Call("step", arguments, Widest(arguments), 2);
			case "refract":
				return Call("refract", arguments, arguments[0].Type, 3);
			case "atan":
				return arguments.Count == 2 ? Call("atan2", arguments, Widest(arguments), 2) : Call("atan", arguments, arguments[0].Type, 1);
			case "inversesqrt":
				return Call("rsqrt", arguments, arguments[0].Type, 1);
			case "fract":
				return Call("frac", arguments, arguments[0].Type, 1);
			case "round":
			case "roundEven":
				return Call("round", arguments, arguments[0].Type, 1);
			case "dFdx":
				return Call("ddx", arguments, arguments[0].Type, 1);
			case "dFdy":
				return Call("ddy", arguments, arguments[0].Type, 1);
			case "dFdxFine":
				// The fine and coarse derivatives exist from Shader Model 5 on.
				context.NeedsShaderModel5 = true;
				return Call("ddx_fine", arguments, arguments[0].Type, 1);
			case "dFdyFine":
				context.NeedsShaderModel5 = true;
				return Call("ddy_fine", arguments, arguments[0].Type, 1);
			case "dFdxCoarse":
				context.NeedsShaderModel5 = true;
				return Call("ddx_coarse", arguments, arguments[0].Type, 1);
			case "dFdyCoarse":
				context.NeedsShaderModel5 = true;
				return Call("ddy_coarse", arguments, arguments[0].Type, 1);
			case "fwidthFine":
			case "fwidthCoarse":
				return Call("fwidth", arguments, arguments[0].Type, 1);
			case "fma":
				return Call("mad", arguments, Widest(arguments), 3);
			case "length":
			case "distance":
			case "dot":
			case "determinant":
				return Call(name, arguments, GlslType.Float, name == "length" || name == "determinant" ? 1 : 2);
			case "cross":
				return Call("cross", arguments, GlslType.Vector(GlslBaseType.Float, 3), 2);
			case "transpose":
				CheckCount(name, arguments, 1);
				return HlslExpression.Primary($"transpose({arguments[0].Text})", GlslType.Matrix(arguments[0].Type.Rows, arguments[0].Type.Columns));
			case "matrixCompMult":
				CheckCount(name, arguments, 2);
				return new HlslExpression($"{arguments[0].At(HlslPrecedence.Multiplicative)} * {arguments[1].At(HlslPrecedence.Multiplicative + 1)}", HlslPrecedence.Multiplicative, arguments[0].Type);
			case "any":
			case "all":
				return Call(name, arguments, GlslType.Bool, 1);
			case "not":
				CheckCount(name, arguments, 1);
				return new HlslExpression($"!{arguments[0].At(HlslPrecedence.Unary)}", HlslPrecedence.Unary, arguments[0].Type);
			case "isnan":
			case "isinf":
				return Call(name, arguments, arguments[0].Type.WithBase(GlslBaseType.Bool), 1);
			case "lessThan":
				return Compare("<", arguments);
			case "lessThanEqual":
				return Compare("<=", arguments);
			case "greaterThan":
				return Compare(">", arguments);
			case "greaterThanEqual":
				return Compare(">=", arguments);
			case "equal":
				return Compare("==", arguments);
			case "notEqual":
				return Compare("!=", arguments);
			case "mix":
				return Mix(arguments);
			case "mod":
				return Mod(arguments, context);
			case "floatBitsToInt":
				return Call("asint", arguments, arguments[0].Type.WithBase(GlslBaseType.Int), 1);
			case "floatBitsToUint":
				return Call("asuint", arguments, arguments[0].Type.WithBase(GlslBaseType.UInt), 1);
			case "intBitsToFloat":
			case "uintBitsToFloat":
				return Call("asfloat", arguments, arguments[0].Type.WithBase(GlslBaseType.Float), 1);
			case "bitCount" or "findLSB" or "findMSB" or "bitfieldReverse" when !context.NeedsShaderModel5:
				// These intrinsics exist from Shader Model 5 on.
				context.NeedsShaderModel5 = true;
				return Translate(name, arguments, context);
			case "bitCount":
				return Call("countbits", arguments, arguments[0].Type.WithBase(GlslBaseType.Int), 1);
			case "findLSB":
				return Call("firstbitlow", arguments, arguments[0].Type.WithBase(GlslBaseType.Int), 1);
			case "findMSB":
				return Call("firstbithigh", arguments, arguments[0].Type.WithBase(GlslBaseType.Int), 1);
			case "bitfieldReverse":
				return Call("reversebits", arguments, arguments[0].Type, 1);
			case "bitfieldExtract":
				CheckCount(name, arguments, 3);
				context.RequireHelper($"bitfieldExtract:{arguments[0].Type.ToHlsl()}", GlesHelperFunctions.BitfieldExtract(arguments[0].Type));
				return Call(GlesHelperFunctions.BitfieldExtractName, arguments, arguments[0].Type, 3);
			case "bitfieldInsert":
				CheckCount(name, arguments, 4);
				context.RequireHelper($"bitfieldInsert:{arguments[0].Type.ToHlsl()}", GlesHelperFunctions.BitfieldInsert(arguments[0].Type));
				return Call(GlesHelperFunctions.BitfieldInsertName, arguments, arguments[0].Type, 4);
			case "packHalf2x16":
				CheckCount(name, arguments, 1);
				context.NeedsShaderModel5 = true;
				context.RequireHelper(name, GlesHelperFunctions.PackHalf2x16);
				return Call(GlesHelperFunctions.PackHalf2x16Name, arguments, GlslType.UInt, 1);
			case "unpackHalf2x16":
				CheckCount(name, arguments, 1);
				context.NeedsShaderModel5 = true;
				context.RequireHelper(name, GlesHelperFunctions.UnpackHalf2x16);
				return Call(GlesHelperFunctions.UnpackHalf2x16Name, arguments, GlslType.Vector(GlslBaseType.Float, 2), 1);
			case "packUnorm4x8":
				CheckCount(name, arguments, 1);
				context.RequireHelper(name, GlesHelperFunctions.PackUnorm4x8);
				return Call(GlesHelperFunctions.PackUnorm4x8Name, arguments, GlslType.UInt, 1);
			case "unpackUnorm4x8":
				CheckCount(name, arguments, 1);
				context.RequireHelper(name, GlesHelperFunctions.UnpackUnorm4x8);
				return Call(GlesHelperFunctions.UnpackUnorm4x8Name, arguments, GlslType.Vector(GlslBaseType.Float, 4), 1);
			case "barrier" when context.Stage == GlesShaderStage.Compute:
				// A compute barrier waits for the group; HLSL only has it together with a memory barrier, and HLSLcc writes the
				// memory barrier of the same DXBC sync as a call of its own before it.
				CheckCount(name, arguments, 0);
				return HlslExpression.Primary("GroupMemoryBarrierWithGroupSync()", GlslType.Void);
			case "memoryBarrierShared" when context.Stage == GlesShaderStage.Compute:
				CheckCount(name, arguments, 0);
				return HlslExpression.Primary("GroupMemoryBarrier()", GlslType.Void);
			case "groupMemoryBarrier" when context.Stage == GlesShaderStage.Compute:
				// Every kind of memory, as other invocations of the group see it.
				CheckCount(name, arguments, 0);
				return HlslExpression.Primary("AllMemoryBarrier()", GlslType.Void);
			case "atomicCounterIncrement" when context.Stage == GlesShaderStage.Compute:
				// Both return the count before the change.
				CheckCount(name, arguments, 1);
				return HlslExpression.Primary($"{arguments[0].At(HlslPrecedence.Postfix)}.IncrementCounter()", GlslType.UInt);
			case "atomicCounterDecrement" when context.Stage == GlesShaderStage.Compute:
				// Both return the count after the change.
				CheckCount(name, arguments, 1);
				return HlslExpression.Primary($"{arguments[0].At(HlslPrecedence.Postfix)}.DecrementCounter()", GlslType.UInt);
			case "memoryBarrier":
			case "memoryBarrierBuffer":
			case "memoryBarrierImage":
			case "memoryBarrierAtomicCounter":
				// Outside compute shaders the barriers order the stage's own writes to buffers and images, which is what
				// DeviceMemoryBarrier does.
				CheckCount(name, arguments, 0);
				context.NeedsShaderModel5 = true;
				return HlslExpression.Primary("DeviceMemoryBarrier()", GlslType.Void);
		}
		throw new GlslTranslationException($"The built-in function {name} has no HLSL translation.");
	}

	private static void CheckCount(string name, IReadOnlyList<HlslExpression> arguments, int count)
	{
		if (arguments.Count != count)
		{
			throw new GlslTranslationException($"{name} takes {count} arguments, not {arguments.Count}.");
		}
	}

	private static HlslExpression Call(string hlslName, IReadOnlyList<HlslExpression> arguments, GlslType type, int count)
	{
		CheckCount(hlslName, arguments, count);
		return HlslExpression.Primary($"{hlslName}({string.Join(", ", arguments.Select(a => a.At(HlslPrecedence.Assignment)))})", type);
	}

	/// <summary>
	/// The result type of a component-wise function: the argument with the most components, so that <c>clamp(v, 0.0, 1.0)</c> is a vector.
	/// </summary>
	private static GlslType Widest(IReadOnlyList<HlslExpression> arguments)
	{
		GlslType result = arguments.Count > 0 ? arguments[0].Type : GlslType.Float;
		foreach (HlslExpression argument in arguments)
		{
			if (argument.Type.ComponentCount > result.ComponentCount)
			{
				result = argument.Type.WithBase(result.Base);
			}
		}
		return result;
	}

	private static HlslExpression Compare(string op, IReadOnlyList<HlslExpression> arguments)
	{
		CheckCount(op, arguments, 2);
		int precedence = HlslPrecedence.Of(op);
		return new HlslExpression($"{arguments[0].At(precedence)} {op} {arguments[1].At(precedence + 1)}", precedence, arguments[0].Type.WithBase(GlslBaseType.Bool));
	}

	/// <summary>
	/// mix(a, b, t) is lerp for a numeric t and a component-wise select for a boolean t.
	/// </summary>
	private static HlslExpression Mix(IReadOnlyList<HlslExpression> arguments)
	{
		CheckCount("mix", arguments, 3);
		if (arguments[2].Type.Base == GlslBaseType.Bool)
		{
			string text = $"{arguments[2].At(HlslPrecedence.LogicalOr)} ? {arguments[1].At(HlslPrecedence.Conditional + 1)} : {arguments[0].At(HlslPrecedence.Conditional)}";
			return new HlslExpression(text, HlslPrecedence.Conditional, Widest(arguments.Take(2).ToList()));
		}
		return Call("lerp", arguments, Widest(arguments), 3);
	}

	/// <summary>
	/// GLSL mod is x - y * floor(x / y), which differs from HLSL fmod for negative values.
	/// </summary>
	private static HlslExpression Mod(IReadOnlyList<HlslExpression> arguments, GlesTranslationContext context)
	{
		CheckCount("mod", arguments, 2);
		GlslType type = Widest(arguments).WithBase(GlslBaseType.Float);
		string hlslType = type.ToHlsl();
		context.RequireHelper($"mod:{hlslType}", GlesHelperFunctions.Mod(hlslType));
		List<string> values = [];
		foreach (HlslExpression argument in arguments)
		{
			values.Add(argument.Type.ComponentCount == type.ComponentCount
				? argument.At(HlslPrecedence.Assignment)
				: $"({hlslType}){argument.At(HlslPrecedence.Unary)}");
		}
		return HlslExpression.Primary($"{GlesHelperFunctions.ModName}({values[0]}, {values[1]})", type);
	}
}
