namespace AssetRipper.ShaderDecompiler.Metal;

/// <summary>
/// How the result type of a built-in function follows from its arguments.
/// </summary>
internal enum MslReturnRule
{
	/// <summary>
	/// The type of the first argument.
	/// </summary>
	FirstArgument,
	/// <summary>
	/// The type of the second argument, as for <c>step</c>.
	/// </summary>
	SecondArgument,
	/// <summary>
	/// The type of the third argument, as for <c>smoothstep</c>.
	/// </summary>
	ThirdArgument,
	/// <summary>
	/// A scalar of the first argument's component type, as for <c>dot</c>.
	/// </summary>
	ScalarOfFirst,
	/// <summary>
	/// A bool of the first argument's shape, as for <c>isnan</c>.
	/// </summary>
	BoolShapeOfFirst,
	/// <summary>
	/// A single bool, as for <c>all</c>.
	/// </summary>
	Bool,
	/// <summary>
	/// The transposed matrix.
	/// </summary>
	Transpose,
}

/// <summary>
/// An MSL built-in function that maps to one HLSL intrinsic with the same arguments.
/// </summary>
/// <param name="HlslName">The HLSL intrinsic.</param>
/// <param name="ReturnRule">How the result type follows from the arguments.</param>
/// <param name="RequiresShaderModel5">Whether the intrinsic needs Shader Model 5.</param>
internal sealed record class MslBuiltinFunction(string HlslName, MslReturnRule ReturnRule, bool RequiresShaderModel5 = false);

/// <summary>
/// The MSL built-in functions that translate one to one into HLSL intrinsics.
/// </summary>
/// <remarks>
/// Functions that change their arguments, such as <c>select</c>, <c>min3</c> or texture methods, are handled by
/// <see cref="MslExpressionTranslator"/>. The <c>fast::</c> and <c>precise::</c> variants map to the same intrinsics:
/// Direct3D has no separate precise math functions.
/// </remarks>
internal static class MslBuiltinFunctions
{
	private static readonly Dictionary<string, MslBuiltinFunction> Functions = new(StringComparer.Ordinal)
	{
		["abs"] = new("abs", MslReturnRule.FirstArgument),
		["sign"] = new("sign", MslReturnRule.FirstArgument),
		["sqrt"] = new("sqrt", MslReturnRule.FirstArgument),
		["rsqrt"] = new("rsqrt", MslReturnRule.FirstArgument),
		["exp"] = new("exp", MslReturnRule.FirstArgument),
		["exp2"] = new("exp2", MslReturnRule.FirstArgument),
		["log"] = new("log", MslReturnRule.FirstArgument),
		["log2"] = new("log2", MslReturnRule.FirstArgument),
		["log10"] = new("log10", MslReturnRule.FirstArgument),
		["sin"] = new("sin", MslReturnRule.FirstArgument),
		["cos"] = new("cos", MslReturnRule.FirstArgument),
		["tan"] = new("tan", MslReturnRule.FirstArgument),
		["asin"] = new("asin", MslReturnRule.FirstArgument),
		["acos"] = new("acos", MslReturnRule.FirstArgument),
		["atan"] = new("atan", MslReturnRule.FirstArgument),
		["atan2"] = new("atan2", MslReturnRule.FirstArgument),
		["sinh"] = new("sinh", MslReturnRule.FirstArgument),
		["cosh"] = new("cosh", MslReturnRule.FirstArgument),
		["tanh"] = new("tanh", MslReturnRule.FirstArgument),
		["floor"] = new("floor", MslReturnRule.FirstArgument),
		["ceil"] = new("ceil", MslReturnRule.FirstArgument),
		["trunc"] = new("trunc", MslReturnRule.FirstArgument),
		// MSL rint rounds half to even, as HLSL round does (round_ne); MSL round rounds half away from zero.
		["rint"] = new("round", MslReturnRule.FirstArgument),
		["round"] = new("round", MslReturnRule.FirstArgument),
		["fract"] = new("frac", MslReturnRule.FirstArgument),
		["saturate"] = new("saturate", MslReturnRule.FirstArgument),
		["normalize"] = new("normalize", MslReturnRule.FirstArgument),
		["dfdx"] = new("ddx", MslReturnRule.FirstArgument),
		["dfdy"] = new("ddy", MslReturnRule.FirstArgument),
		["fwidth"] = new("fwidth", MslReturnRule.FirstArgument),
		["clamp"] = new("clamp", MslReturnRule.FirstArgument),
		["min"] = new("min", MslReturnRule.FirstArgument),
		["max"] = new("max", MslReturnRule.FirstArgument),
		["fmin"] = new("min", MslReturnRule.FirstArgument),
		["fmax"] = new("max", MslReturnRule.FirstArgument),
		["mix"] = new("lerp", MslReturnRule.FirstArgument),
		["fma"] = new("mad", MslReturnRule.FirstArgument),
		["pow"] = new("pow", MslReturnRule.FirstArgument),
		["powr"] = new("pow", MslReturnRule.FirstArgument),
		["fmod"] = new("fmod", MslReturnRule.FirstArgument),
		["ldexp"] = new("ldexp", MslReturnRule.FirstArgument),
		["step"] = new("step", MslReturnRule.SecondArgument),
		["smoothstep"] = new("smoothstep", MslReturnRule.ThirdArgument),
		["reflect"] = new("reflect", MslReturnRule.FirstArgument),
		["refract"] = new("refract", MslReturnRule.FirstArgument),
		["faceforward"] = new("faceforward", MslReturnRule.FirstArgument),
		["cross"] = new("cross", MslReturnRule.FirstArgument),
		["dot"] = new("dot", MslReturnRule.ScalarOfFirst),
		["length"] = new("length", MslReturnRule.ScalarOfFirst),
		["distance"] = new("distance", MslReturnRule.ScalarOfFirst),
		["determinant"] = new("determinant", MslReturnRule.ScalarOfFirst),
		["isnan"] = new("isnan", MslReturnRule.BoolShapeOfFirst),
		["isinf"] = new("isinf", MslReturnRule.BoolShapeOfFirst),
		["isfinite"] = new("isfinite", MslReturnRule.BoolShapeOfFirst),
		["all"] = new("all", MslReturnRule.Bool),
		["any"] = new("any", MslReturnRule.Bool),
		["transpose"] = new("transpose", MslReturnRule.Transpose),
		["popcount"] = new("countbits", MslReturnRule.FirstArgument, true),
		["reverse_bits"] = new("reversebits", MslReturnRule.FirstArgument, true),
	};

	/// <summary>
	/// Finds the built-in function <paramref name="name"/>, ignoring the <c>fast::</c> and <c>precise::</c> namespaces.
	/// </summary>
	public static bool TryGet(string name, [NotNullWhen(true)] out MslBuiltinFunction? function)
	{
		return Functions.TryGetValue(StripMathNamespace(name), out function);
	}

	/// <summary>
	/// Removes the <c>fast::</c> or <c>precise::</c> namespace from a function name.
	/// </summary>
	public static string StripMathNamespace(string name)
	{
		if (name.StartsWith("fast::", StringComparison.Ordinal))
		{
			return name["fast::".Length..];
		}
		if (name.StartsWith("precise::", StringComparison.Ordinal))
		{
			return name["precise::".Length..];
		}
		return name;
	}

	/// <summary>
	/// The result type of <paramref name="function"/> for arguments of <paramref name="argumentTypes"/>.
	/// </summary>
	public static MslType GetReturnType(MslBuiltinFunction function, IReadOnlyList<MslType> argumentTypes)
	{
		MslType first = argumentTypes.Count > 0 ? argumentTypes[0] : MslType.Unknown;
		switch (function.ReturnRule)
		{
			case MslReturnRule.FirstArgument:
				// Scalar arguments next to vectors are broadcast, so the widest known argument decides.
				MslType widest = first;
				foreach (MslType argument in argumentTypes)
				{
					if (argument.Kind == MslTypeKind.Vector && (widest.Kind != MslTypeKind.Vector || argument.Columns > widest.Columns))
					{
						widest = widest.Scalar == MslScalarType.Unknown ? argument : argument.WithScalar(widest.Scalar);
					}
				}
				return widest;
			case MslReturnRule.SecondArgument:
				return argumentTypes.Count > 1 ? argumentTypes[1] : MslType.Unknown;
			case MslReturnRule.ThirdArgument:
				return argumentTypes.Count > 2 ? argumentTypes[2] : MslType.Unknown;
			case MslReturnRule.ScalarOfFirst:
				return first.Scalar == MslScalarType.Unknown ? MslType.Float : MslType.CreateScalar(first.Scalar);
			case MslReturnRule.BoolShapeOfFirst:
				return first.IsNumeric ? first.WithScalar(MslScalarType.Bool) : MslType.Bool;
			case MslReturnRule.Bool:
				return MslType.Bool;
			case MslReturnRule.Transpose:
				return first.Kind == MslTypeKind.Matrix ? MslType.CreateMatrix(first.Scalar, first.Rows, first.Columns) : MslType.Unknown;
			default:
				return MslType.Unknown;
		}
	}
}
