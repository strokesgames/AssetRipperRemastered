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
	/// Reads the default value of an Integer property, which Unity stores as the bits of an int in a float field.
	/// </summary>
	/// <remarks>
	/// Small integers are denormal floats and negative ones are NaNs when read as floats. A normal float with an integral
	/// value is taken as the value itself, in case a file stores it that way.
	/// </remarks>
	public static string FormatIntegerDefault(float stored)
	{
		if (float.IsNormal(stored) && stored == MathF.Round(stored) && MathF.Abs(stored) < 16777216f)
		{
			return ((int)stored).ToString(CultureInfo.InvariantCulture);
		}
		return BitConverter.SingleToInt32Bits(stored).ToString(CultureInfo.InvariantCulture);
	}
}
