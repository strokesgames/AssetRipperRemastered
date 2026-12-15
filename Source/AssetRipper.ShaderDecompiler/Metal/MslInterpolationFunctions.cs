using AssetRipper.ShaderDecompiler.Metal.Syntax;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader;
using System.Globalization;

namespace AssetRipper.ShaderDecompiler.Metal;

/// <summary>
/// Translates the evaluation of fragment inputs at another position: HLSL's <c>EvaluateAttributeCentroid</c>,
/// <c>EvaluateAttributeAtSample</c> and <c>EvaluateAttributeSnapped</c>.
/// </summary>
/// <remarks>
/// <para>
/// HLSLcc writes them as GLSL's <c>interpolateAtCentroid(input.TEXCOORD1.xyxx)</c>, <c>interpolateAtSample(x, sample)</c> and
/// <c>interpolateAtOffset(x, offset)</c>, where the input carries the swizzle of the instruction and the offset is Direct3D's
/// integer offset in sixteenths of a pixel. The swizzle is applied to the evaluated value instead, since HLSL evaluates
/// whole inputs.
/// </para>
/// <para>
/// SPIRV-Cross declares such an input as <c>interpolant&lt;T, interpolation::perspective&gt;</c> and calls its methods:
/// <c>interpolate_at_center()</c> for the plain value, <c>interpolate_at_centroid()</c>, <c>interpolate_at_sample(s)</c> and
/// <c>interpolate_at_offset(o)</c>. Metal measures that offset in pixels from the pixel's upper-left corner, so SPIRV-Cross
/// adds 0.4375 (half a pixel less a sixteenth) to the offset from the center; it is taken off again and scaled to sixteenths.
/// </para>
/// </remarks>
internal static class MslInterpolationFunctions
{
	/// <summary>
	/// Metal's offset of the pixel center that SPIRV-Cross adds to evaluation offsets.
	/// </summary>
	private const double SpirvCrossOffsetBias = 0.4375;

	/// <summary>
	/// Whether <paramref name="name"/> is one of HLSLcc's interpolation functions.
	/// </summary>
	public static bool IsFunction(string name)
	{
		return name is "interpolateAtCentroid" or "interpolateAtSample" or "interpolateAtOffset";
	}

	/// <summary>
	/// Whether <paramref name="name"/> is a method of an MSL <c>interpolant</c>.
	/// </summary>
	public static bool IsMethod(string name)
	{
		return name is "interpolate_at_center" or "interpolate_at_centroid" or "interpolate_at_sample" or "interpolate_at_offset";
	}

	/// <summary>
	/// Translates a call of one of HLSLcc's interpolation functions.
	/// </summary>
	public static MslEmitted TranslateFunction(MslStageContext context, MslExpressionTranslator translator, string name, IReadOnlyList<MslExpression> arguments)
	{
		if (arguments.Count == 0)
		{
			return Unsupported(context, $"{name} without arguments");
		}
		MslExpression attribute = arguments[0];
		string swizzle = string.Empty;
		if (attribute is MslMemberExpression { Target: MslMemberExpression inner } member && MslExpressionTranslator.TryGetSwizzle(member.Member, out _))
		{
			attribute = inner;
			swizzle = member.Member;
		}
		string method = name switch
		{
			"interpolateAtCentroid" => "centroid",
			"interpolateAtSample" => "sample",
			_ => "offset",
		};
		string? offset = null;
		if (method == "offset" && arguments.Count > 1)
		{
			MslEmitted value = translator.Translate(arguments[1]);
			offset = value.Type.Scalar is MslScalarType.Float or MslScalarType.Half ? $"int2(round({value.Wrap(MslPrecedence.Multiplicative)} * 16.0))" : value.Wrap(MslPrecedence.Assignment);
		}
		MslEmitted evaluated = Evaluate(context, translator, attribute, method, arguments.Skip(1).ToList(), offset);
		if (swizzle.Length == 0 || evaluated.Type.Scalar == MslScalarType.Unknown)
		{
			return evaluated;
		}
		return MslEmitted.Value($"{evaluated.Text}.{swizzle}", MslType.CreateVector(evaluated.Type.Scalar, swizzle.Length), MslPrecedence.Postfix);
	}

	/// <summary>
	/// Translates a call of a method of an MSL <c>interpolant</c>.
	/// </summary>
	public static MslEmitted TranslateMethod(MslStageContext context, MslExpressionTranslator translator, MslMemberExpression method, IReadOnlyList<MslExpression> arguments)
	{
		string kind = method.Member["interpolate_at_".Length..];
		if (kind == "center")
		{
			return translator.Translate(method.Target);
		}
		string? offset = null;
		if (kind == "offset" && arguments.Count > 0)
		{
			offset = GetSnappedOffset(context, translator, arguments[0]);
		}
		return Evaluate(context, translator, method.Target, kind, arguments, offset);
	}

	private static MslEmitted Evaluate(MslStageContext context, MslExpressionTranslator translator, MslExpression attribute, string kind, IReadOnlyList<MslExpression> arguments, string? offset)
	{
		MslEmitted value = translator.Translate(attribute);
		if (context.Stage != ShaderType.Fragment || !IsStageInput(context, attribute))
		{
			return Unsupported(context, $"interpolation at {kind} of a value that is not a fragment input");
		}
		context.RequiresShaderModel5 = true;
		switch (kind)
		{
			case "centroid":
				return MslEmitted.Value($"EvaluateAttributeCentroid({value.Text})", value.Type, MslPrecedence.Primary);
			case "sample" when arguments.Count > 0:
				return MslEmitted.Value($"EvaluateAttributeAtSample({value.Text}, {translator.Translate(arguments[0]).Wrap(MslPrecedence.Assignment)})", value.Type, MslPrecedence.Primary);
			case "offset" when offset is not null:
				return MslEmitted.Value($"EvaluateAttributeSnapped({value.Text}, {offset})", value.Type, MslPrecedence.Primary);
			default:
				return Unsupported(context, $"interpolation at {kind}");
		}
	}

	/// <summary>
	/// The integer offset in sixteenths of a pixel from the center for a SPIRV-Cross offset from the upper-left corner.
	/// </summary>
	private static string GetSnappedOffset(MslStageContext context, MslExpressionTranslator translator, MslExpression offset)
	{
		if (offset is MslBinaryExpression { Operator: "+" } sum && context.Constants.TryEvaluate(sum.Right) is { } bias && Math.Abs(bias.Real - SpirvCrossOffsetBias) < 1e-6)
		{
			return $"int2(round({translator.Translate(sum.Left).Wrap(MslPrecedence.Multiplicative)} * 16.0))";
		}
		string bias16 = (SpirvCrossOffsetBias * 16).ToString("0.0", CultureInfo.InvariantCulture);
		return $"int2(round({translator.Translate(offset).Wrap(MslPrecedence.Multiplicative)} * 16.0 - {bias16}))";
	}

	/// <summary>
	/// Whether <paramref name="expression"/> is a member of the stage input struct, which HLSL can evaluate at other positions.
	/// </summary>
	private static bool IsStageInput(MslStageContext context, MslExpression expression)
	{
		return expression is MslMemberExpression { Target: MslIdentifierExpression identifier, IsArrow: false }
			&& string.Equals(identifier.Name, context.StageInputName, StringComparison.Ordinal);
	}

	private static MslEmitted Unsupported(MslStageContext context, string construct)
	{
		context.ReportUnsupported(construct);
		return MslEmitted.Value($"0 /* unsupported: {construct} */", MslType.Unknown, MslPrecedence.Primary);
	}
}
