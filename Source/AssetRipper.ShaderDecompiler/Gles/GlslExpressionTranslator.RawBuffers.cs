using System.Globalization;

namespace AssetRipper.ShaderDecompiler.Gles;

internal sealed partial class GlslExpressionTranslator
{
	/// <summary>
	/// Whether <paramref name="expression"/> is an element of a raw buffer's word array (see
	/// <see cref="GlesTranslationContext.RawBuffers"/>), and which.
	/// </summary>
	private bool TryGetRawElement(GlslExpression expression, [NotNullWhen(true)] out string? buffer, [NotNullWhen(true)] out GlslExpression? index)
	{
		if (expression is GlslIndexExpression { Target: GlslIdentifierExpression identifier } indexed
			&& context.RawBuffers.TryGetValue(identifier.Name, out buffer) && context.Globals.TryGetValue(identifier.Name, out GlslSymbol? global)
			&& ReferenceEquals(context.Find(identifier.Name), global))
		{
			index = indexed.Index;
			return true;
		}
		buffer = null;
		index = null;
		return false;
	}

	/// <summary>
	/// The byte address of a word of a raw buffer.
	/// </summary>
	/// <remarks>
	/// HLSLcc reads the words of a DXBC raw access at a byte address <c>a</c> as <c>buf[(a &gt;&gt; 2) + k]</c>; that is the address
	/// <c>a + 4k</c>, since raw buffer accesses ignore the two low bits of the address, so the original address is written again.
	/// Any other index is multiplied by 4.
	/// </remarks>
	private string TranslateRawAddress(GlslExpression index)
	{
		(GlslExpression wordIndex, long offset) = index switch
		{
			GlslBinaryExpression { Operator: "+" } sum when TryEvaluateConstant(sum.Right, out long constant) => (sum.Left, constant),
			_ => (index, 0L),
		};
		if (wordIndex is GlslBinaryExpression { Operator: ">>" } shift && TryEvaluateConstant(shift.Right, out long bits) && bits == 2)
		{
			string address = $"uint({Translate(shift.Left).At(HlslPrecedence.Assignment)})";
			return offset == 0 ? address : string.Create(CultureInfo.InvariantCulture, $"{address} + {checked(offset * 4)}u");
		}
		return $"uint({Translate(index).At(HlslPrecedence.Assignment)}) << 2";
	}

	/// <summary>
	/// A write of a word of a raw buffer, <c>buf[i] = v</c>, as a Store at its byte address.
	/// </summary>
	private HlslExpression TranslateRawStore(GlslAssignmentExpression assignment, string buffer, GlslExpression index)
	{
		if (assignment.Operator != "=")
		{
			throw new GlslTranslationException($"The compound assignment {assignment.Operator} to a raw buffer word is not supported.");
		}
		string address = TranslateRawAddress(index);
		HlslExpression value = Translate(assignment.Value);
		string word = value.Type.Base switch
		{
			GlslBaseType.UInt => value.At(HlslPrecedence.Assignment),
			GlslBaseType.Float => $"asuint({value.At(HlslPrecedence.Assignment)})",
			_ => $"uint({value.At(HlslPrecedence.Assignment)})",
		};
		return new HlslExpression($"{buffer}.Store({address}, {word})", HlslPrecedence.Primary, GlslType.Void);
	}
}
