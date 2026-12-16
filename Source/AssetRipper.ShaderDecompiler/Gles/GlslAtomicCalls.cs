using System.Globalization;

namespace AssetRipper.ShaderDecompiler.Gles;

/// <summary>
/// Translates GLSL atomic functions on storage buffer and image memory to HLSL Interlocked functions.
/// </summary>
/// <remarks>
/// <para>
/// GLSL atomics are expressions that return the original value; HLSL's Interlocked functions are statements that return it through an
/// out argument. An atomic whose value the code uses is therefore written as a declaration and a call in
/// <see cref="GlesTranslationContext.PendingStatements"/>, which the statement writer puts before the statement, and the expression
/// becomes the temporary. Moving the atomic before its statement keeps the order of memory operations because a statement has at most
/// the atomic's own side effect; an atomic that runs only under a condition inside its statement (a loop condition, the right side of
/// <c>&amp;&amp;</c>) cannot be moved and is rejected by the callers.
/// </para>
/// <para>
/// The image atomics (imageAtomicAdd and so on) take the texel the image and coordinate select, see <see cref="GlslImageCalls"/>.
/// </para>
/// </remarks>
internal static class GlslAtomicCalls
{
	/// <summary>
	/// The prefix of the temporaries that hold the original values.
	/// </summary>
	public const string TemporaryPrefix = "glsl_atomic";

	/// <summary>
	/// Whether <paramref name="name"/> is a GLSL atomic function on buffer or shared memory.
	/// </summary>
	public static bool IsAtomicFunction(string name)
	{
		return name is "atomicAdd" or "atomicMin" or "atomicMax" or "atomicAnd" or "atomicOr" or "atomicXor" or "atomicExchange" or "atomicCompSwap";
	}

	/// <summary>
	/// Translates an atomic operation on <paramref name="destination"/>.
	/// </summary>
	/// <param name="name">The GLSL function name, such as atomicAdd or imageAtomicAdd.</param>
	/// <param name="destination">The memory the atomic changes: a storage buffer element or an image texel.</param>
	/// <param name="operands">The value, or for a compare and swap the comparison value and then the value.</param>
	/// <param name="context">The stage context, which receives the statements for a used result.</param>
	/// <param name="resultUsed">Whether the code uses the original value. When false, the result is the statement without semicolon.</param>
	/// <exception cref="GlslTranslationException">The arguments do not fit the function.</exception>
	public static HlslExpression Translate(string name, HlslExpression destination, IReadOnlyList<HlslExpression> operands, GlesTranslationContext context, bool resultUsed)
	{
		string operation = name.StartsWith("imageAtomic", StringComparison.Ordinal) ? name["imageAtomic".Length..] : name["atomic".Length..];
		int expected = operation == "CompSwap" ? 2 : 1;
		if (operands.Count != expected)
		{
			throw new GlslTranslationException($"{name} takes {expected + 1} arguments after the image, not {operands.Count + 1}.");
		}
		if (!destination.Type.IsScalar)
		{
			throw new GlslTranslationException($"{name} needs a scalar memory location, not {destination.Type}.");
		}
		context.NeedsShaderModel5 = true;
		string target = destination.At(HlslPrecedence.Assignment);
		string values = string.Join(", ", operands.Select(o => o.At(HlslPrecedence.Assignment)));
		GlslType type = GlslType.Scalar(destination.Type.Base);

		// HLSL's exchange always returns the original value; a compare and swap without a used result is a compare and store.
		if (!resultUsed && operation != "Exchange")
		{
			string function = operation == "CompSwap" ? "InterlockedCompareStore" : $"Interlocked{operation}";
			return new HlslExpression($"{function}({target}, {values})", HlslPrecedence.Primary, GlslType.Void);
		}
		string temporary = string.Create(CultureInfo.InvariantCulture, $"{TemporaryPrefix}{context.TemporaryCount}");
		context.TemporaryCount++;
		string hlslFunction = operation == "CompSwap" ? "InterlockedCompareExchange" : $"Interlocked{operation}";
		context.PendingStatements.Add($"{type.ToHlsl()} {temporary};");
		string call = $"{hlslFunction}({target}, {values}, {temporary})";
		if (!resultUsed)
		{
			return new HlslExpression(call, HlslPrecedence.Primary, GlslType.Void);
		}
		context.PendingStatements.Add($"{call};");
		return HlslExpression.Primary(temporary, type);
	}

	/// <summary>
	/// Translates an atomic operation on a word of a raw buffer, which HLSL writes as a method of the buffer at a byte address.
	/// </summary>
	/// <param name="name">The GLSL function name, such as atomicAdd.</param>
	/// <param name="buffer">The HLSL name of the byte address buffer.</param>
	/// <param name="address">The byte address of the word.</param>
	/// <param name="operands">The value, or for a compare and swap the comparison value and then the value.</param>
	/// <param name="context">The stage context, which receives the statements for a used result.</param>
	/// <param name="resultUsed">Whether the code uses the original value. When false, the result is the statement without semicolon.</param>
	/// <exception cref="GlslTranslationException">The arguments do not fit the function.</exception>
	public static HlslExpression TranslateRaw(string name, string buffer, string address, IReadOnlyList<HlslExpression> operands, GlesTranslationContext context, bool resultUsed)
	{
		string operation = name["atomic".Length..];
		int expected = operation == "CompSwap" ? 2 : 1;
		if (operands.Count != expected)
		{
			throw new GlslTranslationException($"{name} takes {expected + 1} arguments, not {operands.Count + 1}.");
		}
		context.NeedsShaderModel5 = true;
		string values = string.Join(", ", operands.Select(o => $"uint({o.At(HlslPrecedence.Assignment)})"));
		if (!resultUsed && operation != "Exchange")
		{
			string function = operation == "CompSwap" ? "InterlockedCompareStore" : $"Interlocked{operation}";
			return new HlslExpression($"{buffer}.{function}({address}, {values})", HlslPrecedence.Primary, GlslType.Void);
		}
		string temporary = string.Create(CultureInfo.InvariantCulture, $"{TemporaryPrefix}{context.TemporaryCount}");
		context.TemporaryCount++;
		string hlslFunction = operation == "CompSwap" ? "InterlockedCompareExchange" : $"Interlocked{operation}";
		context.PendingStatements.Add($"uint {temporary};");
		string call = $"{buffer}.{hlslFunction}({address}, {values}, {temporary})";
		if (!resultUsed)
		{
			return new HlslExpression(call, HlslPrecedence.Primary, GlslType.Void);
		}
		context.PendingStatements.Add($"{call};");
		return HlslExpression.Primary(temporary, GlslType.UInt);
	}
}
