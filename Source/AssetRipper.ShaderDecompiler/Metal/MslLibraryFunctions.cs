using AssetRipper.ShaderDecompiler.Metal.Syntax;

namespace AssetRipper.ShaderDecompiler.Metal;

/// <summary>
/// Translates the Metal standard library functions that have no HLSL intrinsic of the same shape: bit operations
/// (<c>clz</c>, <c>ctz</c>, <c>extract_bits</c>, <c>insert_bits</c>, <c>rotate</c>), math with a reference parameter
/// (<c>sincos</c>, <c>frexp</c>), and functions HLSL lacks (<c>fdim</c>, <c>length_squared</c>, <c>sinpi</c>, <c>asinh</c> and
/// others). SIMD-group and quad-group functions are handled by <see cref="MslSimdFunctions"/>.
/// </summary>
/// <remarks>
/// A function that reads an argument more than once or needs locals becomes an HLSL helper named <c>mtl_</c> plus the MSL
/// name, written once per argument type (HLSL overloads by type), so arguments are evaluated once as in MSL.
/// </remarks>
internal sealed class MslLibraryFunctions(MslStageContext context)
{
	private const string Pi = "3.14159265358979";

	private readonly MslSimdFunctions simd = new(context, context.Helpers);

	/// <summary>
	/// Translates the library function <paramref name="name"/> when it is one of these.
	/// </summary>
	/// <param name="name">The function name without the <c>fast::</c> or <c>precise::</c> namespace.</param>
	/// <param name="expressions">The argument expressions.</param>
	/// <param name="arguments">The translated arguments.</param>
	/// <param name="result">The translated call.</param>
	public bool TryTranslate(string name, IReadOnlyList<MslExpression> expressions, IReadOnlyList<MslEmitted> arguments, [NotNullWhen(true)] out MslEmitted? result)
	{
		if (simd.TryTranslate(name, expressions, arguments, out result))
		{
			return true;
		}
		result = (name, arguments.Count) switch
		{
			("clz", 1) => Helper("clz", arguments, IntegerType(arguments[0]), CountLeadingZeros),
			("ctz", 1) => Helper("ctz", arguments, IntegerType(arguments[0]), CountTrailingZeros),
			("extract_bits", 3) => Helper("extract_bits", arguments, IntegerType(arguments[0]), ExtractBits),
			("insert_bits", 4) => Helper("insert_bits", arguments, IntegerType(arguments[0]), InsertBits),
			("rotate", 2) => Helper("rotate", arguments, IntegerType(arguments[0]), Rotate),
			("absdiff", 2) => Helper("absdiff", arguments, arguments[0].Type, AbsoluteDifference),
			("sincos", 2) => Helper("sincos", arguments, FloatType(arguments[0]), SineCosine),
			("frexp", 2) => Helper("frexp", arguments, FloatType(arguments[0]), FractionExponent),
			("asinh", 1) => Helper("asinh", arguments, FloatType(arguments[0]), static (_, _) => ["return log(x + sqrt(x * x + 1.0));"]),
			("acosh", 1) => Helper("acosh", arguments, FloatType(arguments[0]), static (_, _) => ["return log(x + sqrt(x * x - 1.0));"]),
			("atanh", 1) => Helper("atanh", arguments, FloatType(arguments[0]), static (_, _) => ["return 0.5 * log((1.0 + x) / (1.0 - x));"]),
			("length_squared", 1) => Helper("length_squared", arguments, FloatType(arguments[0]), static (_, _) => ["return dot(x, x);"]),
			("distance_squared", 2) => Helper("distance_squared", arguments, FloatType(arguments[0]), static (_, _) => ["return dot(x - y, x - y);"]),
			("fdim", 2) => MslEmitted.Value($"max({arguments[0].Wrap(MslPrecedence.Additive)} - {arguments[1].Wrap(MslPrecedence.Multiplicative)}, 0.0)", arguments[0].Type, MslPrecedence.Primary),
			("sinpi" or "cospi" or "tanpi", 1) => MslEmitted.Value($"{name[..3]}({arguments[0].Wrap(MslPrecedence.Multiplicative)} * {Pi})", arguments[0].Type, MslPrecedence.Primary),
			("signbit", 1) => MslEmitted.Value($"asint({arguments[0].Text}) < 0", BoolShape(arguments[0].Type), MslPrecedence.Relational),
			("isordered", 2) => MslEmitted.Value($"!isnan({arguments[0].Text}) && !isnan({arguments[1].Text})", BoolShape(arguments[0].Type), MslPrecedence.LogicalAnd),
			("isunordered", 2) => MslEmitted.Value($"isnan({arguments[0].Text}) || isnan({arguments[1].Text})", BoolShape(arguments[0].Type), MslPrecedence.LogicalOr),
			("modf", 2) => MslEmitted.Value($"modf({arguments[0].Text}, {arguments[1].Text})", arguments[0].Type, MslPrecedence.Primary),
			("fmin3" or "fmax3", 3) => MslEmitted.Value($"{name[1..4]}({name[1..4]}({arguments[0].Text}, {arguments[1].Text}), {arguments[2].Text})", arguments[0].Type, MslPrecedence.Primary),
			("fmedian3", 3) => Helper("median3", arguments, arguments[0].Type, static (_, _) => ["return max(min(x, y), min(max(x, y), z));"]),
			_ => null,
		};
		return result is not null;
	}

	/// <summary>
	/// Translates <c>threadgroup_barrier(flags)</c> and <c>simdgroup_barrier(flags)</c> to the barrier that waits for the group
	/// and orders the memory the flags name: threadgroup memory, device memory and textures, or both.
	/// </summary>
	/// <remarks>
	/// HLSL has no barrier for a SIMD-group alone, so a SIMD-group barrier waits for the whole group, which is stronger.
	/// </remarks>
	public static MslEmitted TranslateBarrier(MslStageContext context, IReadOnlyList<MslExpression> arguments)
	{
		HashSet<string> flags = new(StringComparer.Ordinal);
		foreach (MslExpression argument in arguments)
		{
			CollectNames(argument, flags);
		}
		bool group = flags.Contains("mem_flags::mem_threadgroup");
		bool device = flags.Contains("mem_flags::mem_device") || flags.Contains("mem_flags::mem_texture");
		if (!context.IsKernel)
		{
			context.ReportUnsupported("barrier outside a kernel");
		}
		string barrier = (group, device) switch
		{
			(true, true) => "AllMemoryBarrierWithGroupSync",
			(false, true) => "DeviceMemoryBarrierWithGroupSync",
			_ => "GroupMemoryBarrierWithGroupSync",
		};
		return MslEmitted.Value($"{barrier}()", MslType.Void, MslPrecedence.Primary);
	}

	private static void CollectNames(MslExpression expression, HashSet<string> names)
	{
		switch (expression)
		{
			case MslIdentifierExpression identifier:
				names.Add(identifier.Name.StartsWith("metal::", StringComparison.Ordinal) ? identifier.Name["metal::".Length..] : identifier.Name);
				break;
			case MslBinaryExpression binary:
				CollectNames(binary.Left, names);
				CollectNames(binary.Right, names);
				break;
		}
	}

	/// <summary>
	/// The type of an integer argument; an unknown type is taken as <c>uint</c>, the type HLSLcc uses for bit operations.
	/// </summary>
	private static MslType IntegerType(MslEmitted argument)
	{
		return argument.Type.Scalar is MslScalarType.Int or MslScalarType.UInt ? argument.Type : MslType.UInt;
	}

	private static MslType FloatType(MslEmitted argument)
	{
		return argument.Type.Scalar is MslScalarType.Float or MslScalarType.Half ? argument.Type : MslType.Float;
	}

	private static MslType BoolShape(MslType type)
	{
		return type.IsNumeric ? type.WithScalar(MslScalarType.Bool) : MslType.Bool;
	}

	/// <summary>
	/// Declares the helper <c>mtl_<paramref name="name"/></c> for arguments of <paramref name="type"/> and calls it.
	/// </summary>
	/// <param name="name">The MSL function name.</param>
	/// <param name="arguments">The translated arguments.</param>
	/// <param name="type">The type of the first argument, which the helper is written for.</param>
	/// <param name="body">Writes the body from the HLSL type and its unsigned form; the parameters are <c>x</c>, <c>y</c>, <c>z</c> and <c>w</c>.</param>
	private MslEmitted Helper(string name, IReadOnlyList<MslEmitted> arguments, MslType type, Func<string, string, string[]> body)
	{
		if (!type.IsNumeric || type.Kind == MslTypeKind.Matrix)
		{
			context.ReportUnsupported($"function {name} of {type}");
			return MslEmitted.Value($"0 /* unsupported: function {name} */", MslType.Unknown, MslPrecedence.Primary);
		}
		string hlslType = type.GetHlslName();
		string unsigned = type.WithScalar(MslScalarType.UInt).GetHlslName();
		string function = "mtl_" + name;
		(string signature, MslType returnType) = Signature(name, type, hlslType);
		context.Helpers.RequestFunction($"{function}({hlslType})", () =>
		{
			List<string> lines = [$"{returnType.GetHlslName()} {function}({signature})", "{"];
			lines.AddRange(body(hlslType, unsigned).Select(l => "\t" + l));
			lines.Add("}");
			return lines;
		});
		if (name is "clz" or "ctz" or "extract_bits" or "insert_bits" or "rotate" or "absdiff")
		{
			context.RequiresShaderModel5 = true;
		}
		return MslEmitted.Value($"{function}({string.Join(", ", arguments.Select(a => a.Wrap(MslPrecedence.Assignment)))})", returnType, MslPrecedence.Primary);
	}

	private static (string Signature, MslType ReturnType) Signature(string name, MslType type, string hlslType)
	{
		MslType scalar = MslType.CreateScalar(type.Scalar);
		return name switch
		{
			"extract_bits" => ($"{hlslType} x, uint y, uint z", type),
			"insert_bits" => ($"{hlslType} x, {hlslType} y, uint z, uint w", type),
			"median3" => ($"{hlslType} x, {hlslType} y, {hlslType} z", type),
			"absdiff" => ($"{hlslType} x, {hlslType} y", type.Scalar == MslScalarType.Int ? type.WithScalar(MslScalarType.UInt) : type),
			"rotate" => ($"{hlslType} x, {hlslType} y", type),
			"distance_squared" => ($"{hlslType} x, {hlslType} y", scalar),
			"sincos" => ($"{hlslType} x, out {hlslType} y", type),
			"frexp" => ($"{hlslType} x, out {type.WithScalar(MslScalarType.Int).GetHlslName()} y", type),
			"length_squared" => ($"{hlslType} x", scalar),
			_ => ($"{hlslType} x", type),
		};
	}

	private static string[] CountLeadingZeros(string type, string unsigned)
	{
		// MSL counts 32 zeros in 0; firstbithigh returns the index of the highest set bit, or ~0u for 0.
		return [$"{unsigned} u = ({unsigned})x;", $"return ({type})(u == 0u ? 32u : 31u - firstbithigh(u));"];
	}

	private static string[] CountTrailingZeros(string type, string unsigned)
	{
		return [$"{unsigned} u = ({unsigned})x;", $"return ({type})(u == 0u ? 32u : firstbitlow(u));"];
	}

	private static string[] ExtractBits(string type, string unsigned)
	{
		// Signed values are sign extended by the arithmetic right shift; shifts by 32 are not defined in HLSL.
		return type.StartsWith("int", StringComparison.Ordinal)
			? ["if (z == 0u)", "{", "\treturn 0;", "}", "return (x << (32u - y - z)) >> (32u - z);"]
			: ["if (z == 0u)", "{", "\treturn 0u;", "}", "return (x >> y) & (z >= 32u ? 0xFFFFFFFFu : (1u << z) - 1u);"];
	}

	private static string[] InsertBits(string type, string unsigned)
	{
		return
		[
			"uint mask = (w >= 32u ? 0xFFFFFFFFu : (1u << w) - 1u) << z;",
			$"return ({type})((({unsigned})x & ~mask) | ((({unsigned})y << z) & mask));",
		];
	}

	private static string[] Rotate(string type, string unsigned)
	{
		// HLSL masks shift counts to 5 bits, so a rotation by 0 shifts right by 0 and still gives x.
		return [$"{unsigned} u = ({unsigned})x;", $"{unsigned} n = ({unsigned})y & 31u;", $"return ({type})((u << n) | (u >> ((32u - n) & 31u)));"];
	}

	private static string[] AbsoluteDifference(string type, string unsigned)
	{
		return type.StartsWith("float", StringComparison.Ordinal) || type.StartsWith("half", StringComparison.Ordinal)
			? ["return abs(x - y);"]
			: [$"return ({unsigned})(max(x, y) - min(x, y));"];
	}

	private static string[] SineCosine(string type, string unsigned)
	{
		// MSL returns the sine and writes the cosine to its reference parameter.
		return [$"{type} s;", "sincos(x, s, y);", "return s;"];
	}

	private static string[] FractionExponent(string type, string unsigned)
	{
		// HLSL's frexp writes a float exponent, MSL's an integer one.
		return [$"{type} e;", $"{type} m = frexp(x, e);", "y = e;", "return m;"];
	}

	/// <summary>
	/// Translates <c>as_type</c> between 16-bit floats and 32-bit values, which HLSL writes with <c>f16tof32</c> and <c>f32tof16</c>.
	/// </summary>
	/// <returns>The translated conversion, or null when it is not between 16-bit floats and 32-bit or 16-bit integers.</returns>
	public MslEmitted? TryTranslateHalfConversion(MslType target, MslEmitted value)
	{
		MslType source = value.Type;
		if (target.Scalar == MslScalarType.Half && source.Scalar != MslScalarType.Half && source.IsNumeric)
		{
			// as_type<half2>(uint) and as_type<half4>(uint2) unpack two halves from each word; as_type<half>(ushort) one.
			context.RequiresShaderModel5 = true;
			string words = source.Scalar == MslScalarType.UInt ? value.Text : $"asuint({value.Text})";
			if (target.ComponentCount == 1)
			{
				return MslEmitted.Value($"f16tof32({words})", target, MslPrecedence.Primary);
			}
			if (target.ComponentCount == source.ComponentCount * 2)
			{
				string helper = RequestHalfHelper(source.ComponentCount, unpack: true);
				return MslEmitted.Value($"{helper}({words})", target, MslPrecedence.Primary);
			}
			return null;
		}
		if (source.Scalar == MslScalarType.Half && target.Scalar != MslScalarType.Half && target.IsNumeric)
		{
			context.RequiresShaderModel5 = true;
			string packed;
			if (source.ComponentCount == 1)
			{
				packed = $"f32tof16({value.Text})";
			}
			else if (source.ComponentCount == target.ComponentCount * 2)
			{
				packed = $"{RequestHalfHelper(target.ComponentCount, unpack: false)}({value.Text})";
			}
			else
			{
				return null;
			}
			string text = target.Scalar switch
			{
				MslScalarType.Float => $"asfloat({packed})",
				MslScalarType.Int => $"asint({packed})",
				_ => packed,
			};
			return MslEmitted.Value(text, target, MslPrecedence.Primary);
		}
		return null;
	}

	private string RequestHalfHelper(int words, bool unpack)
	{
		string wordType = MslType.CreateVector(MslScalarType.UInt, words).GetHlslName();
		string halfType = MslType.CreateVector(MslScalarType.Float, words * 2).GetHlslName();
		string name = unpack ? "mtl_UnpackHalves" : "mtl_PackHalves";
		context.Helpers.RequestFunction($"{name}({(unpack ? wordType : halfType)})", () => unpack
			? [$"{halfType} {name}({wordType} x)", "{", words == 1 ? "\treturn float2(f16tof32(x), f16tof32(x >> 16));" : "\treturn float4(f16tof32(x.x), f16tof32(x.x >> 16), f16tof32(x.y), f16tof32(x.y >> 16));", "}"]
			: [$"{wordType} {name}({halfType} x)", "{", words == 1 ? "\treturn f32tof16(x.x) | (f32tof16(x.y) << 16);" : "\treturn uint2(f32tof16(x.x) | (f32tof16(x.y) << 16), f32tof16(x.z) | (f32tof16(x.w) << 16));", "}"]);
		return name;
	}
}
