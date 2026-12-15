using System.Globalization;

namespace AssetRipper.ShaderDecompiler.ShaderLab;

/// <summary>
/// Formats the numbers of ShaderLab property declarations so that Unity's ShaderLab parser reads them back.
/// </summary>
/// <remarks>
/// The ShaderLab lexer has no exponent notation: <c>1E-05</c> is read as the number 1, a name <c>E</c> and the number
/// -05, which fails to parse, so numbers are written in plain decimal notation. Integer properties (Unity 2021.1 and
/// later) store their default value as the bits of an int in the float field.
/// </remarks>
internal static class ShaderLabNumbers
{
	/// <summary>
	/// The smallest magnitude an Integer default is read as a float rather than as integer bits.
	/// </summary>
	private const float SmallestOrdinaryFloat = 1e-30f;

	/// <summary>
	/// The magnitude from which a float no longer fits an int.
	/// </summary>
	private const float IntegerLimit = 2147483648f;

	/// <summary>
	/// Writes <paramref name="value"/> in plain decimal notation, with the shortest digits that read back as the same float
	/// where the decimal type can hold them.
	/// </summary>
	public static string Format(float value)
	{
		string text = value.ToString(CultureInfo.InvariantCulture);
		if (!text.Contains('E', StringComparison.Ordinal) || !float.IsFinite(value))
		{
			return text;
		}
		if (MathF.Abs(value) >= 1)
		{
			return value.ToString("F0", CultureInfo.InvariantCulture);
		}
		// Below 1e-28, decimal rounds to zero, which is also what such a value means to a material.
		decimal exact = decimal.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture);
		return exact.ToString(CultureInfo.InvariantCulture);
	}

	/// <summary>
	/// Writes the default value of an Integer property, as <see cref="ReadIntegerDefault"/> reads it.
	/// </summary>
	public static string FormatIntegerDefault(float stored)
	{
		return ReadIntegerDefault(stored).ToString(CultureInfo.InvariantCulture);
	}

	/// <summary>
	/// Reads the default value of an Integer property, which Unity stores as the bits of an int in a float field.
	/// </summary>
	/// <remarks>
	/// The bits of every integer below 2^27 are denormal or tiny floats, and the bits of negative integers are NaNs, so those
	/// are read as the integer the bits hold. A float field that holds an ordinary number (an older or hand-made asset) is
	/// read as that number, rounded.
	/// </remarks>
	public static int ReadIntegerDefault(float stored)
	{
		if (float.IsFinite(stored) && (stored == 0 || (MathF.Abs(stored) >= SmallestOrdinaryFloat && MathF.Abs(stored) < IntegerLimit)))
		{
			return (int)MathF.Round(stored);
		}
		return BitConverter.SingleToInt32Bits(stored);
	}
}
