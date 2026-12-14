using System.Globalization;

namespace AssetRipper.Import.Platforms.Android;

/// <summary>
/// An attribute of an element in Android binary XML.
/// </summary>
/// <param name="Namespace">The namespace URI, or <see langword="null"/> when the attribute has none.</param>
/// <param name="Name">The attribute name, or <see langword="null"/> when the string is missing.</param>
/// <param name="ResourceId">The Android resource id of the attribute name, or 0 when the resource map has no entry.</param>
/// <param name="RawValue">The original string value, or <see langword="null"/> when the compiler did not keep it.</param>
/// <param name="DataType">The type of the typed value, one of the <c>Type*</c> constants.</param>
/// <param name="Data">The typed value's 32-bit payload.</param>
/// <param name="StringData">The string the typed value refers to when <paramref name="DataType"/> is <see cref="TypeString"/>.</param>
public sealed record AndroidXmlAttribute(
	string? Namespace,
	string? Name,
	uint ResourceId,
	string? RawValue,
	byte DataType,
	uint Data,
	string? StringData)
{
	/// <summary>
	/// The typed value is a reference into the string pool.
	/// </summary>
	public const byte TypeString = 0x03;
	/// <summary>
	/// The typed value is a decimal integer.
	/// </summary>
	public const byte TypeIntDecimal = 0x10;
	/// <summary>
	/// The typed value is a hexadecimal integer.
	/// </summary>
	public const byte TypeIntHexadecimal = 0x11;

	/// <summary>
	/// Gets the value as a string, preferring the typed string value over the raw value.
	/// </summary>
	public string? GetStringValue()
	{
		return DataType == TypeString ? StringData ?? RawValue : RawValue;
	}

	/// <summary>
	/// Gets the value as an integer, from either an integer typed value or a string holding a decimal number.
	/// </summary>
	/// <returns>The integer, or <see langword="null"/> when the value is not an integer.</returns>
	public int? GetIntegerValue()
	{
		if (DataType is TypeIntDecimal or TypeIntHexadecimal)
		{
			// The payload is a two's complement 32-bit integer.
			return unchecked((int)Data);
		}

		string? text = GetStringValue();
		if (text is not null && int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value))
		{
			return value;
		}
		return null;
	}
}
