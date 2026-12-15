using System.Globalization;

namespace AssetRipper.ShaderDecompiler.ShaderLab;

/// <summary>
/// Formats the default value of an <c>Integer</c> shader property.
/// </summary>
/// <remarks>
/// Unity keeps the default of an Integer property in the float slot of the serialized property as the bits of the integer,
/// so 6 reads as 8.4E-45. ShaderLab does not accept that number, and the value would be wrong anyway.
/// A slot that holds an ordinary float (an older or hand-made asset) is written as that number, rounded.
/// </remarks>
internal static class IntegerPropertyDefault
{
	/// <summary>
	/// The smallest magnitude read as a float rather than as integer bits; the bits of every integer below 2^27 are smaller.
	/// </summary>
	private const float SmallestFloat = 1e-30f;

	/// <summary>
	/// The default value of an Integer property as ShaderLab text.
	/// </summary>
	public static string Format(float value)
	{
		if (float.IsFinite(value) && (value == 0 || MathF.Abs(value) >= SmallestFloat))
		{
			return ((int)MathF.Round(value)).ToString(CultureInfo.InvariantCulture);
		}
		return BitConverter.SingleToInt32Bits(value).ToString(CultureInfo.InvariantCulture);
	}
}
