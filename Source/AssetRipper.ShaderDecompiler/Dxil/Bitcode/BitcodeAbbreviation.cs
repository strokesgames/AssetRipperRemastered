namespace AssetRipper.ShaderDecompiler.Dxil.Bitcode;

/// <summary>
/// An abbreviation: the encoding of each field of the records that use it.
/// </summary>
/// <param name="Operands">The field encodings in order. An array encoding is followed by the encoding of its elements.</param>
internal sealed record class BitcodeAbbreviation(IReadOnlyList<BitcodeAbbreviationOperand> Operands);

/// <summary>
/// The encoding of one abbreviation field.
/// </summary>
/// <param name="Encoding">How the field is stored.</param>
/// <param name="Value">The literal value, or the bit width of a fixed or VBR field.</param>
internal readonly record struct BitcodeAbbreviationOperand(BitcodeEncoding Encoding, ulong Value);

/// <summary>
/// The encodings an abbreviation field can have.
/// </summary>
internal enum BitcodeEncoding
{
	/// <summary>
	/// A constant that is not stored.
	/// </summary>
	Literal = 0,

	/// <summary>
	/// A fixed-width field.
	/// </summary>
	Fixed = 1,

	/// <summary>
	/// A variable bit rate field.
	/// </summary>
	Vbr = 2,

	/// <summary>
	/// A count followed by that many elements of the next encoding.
	/// </summary>
	Array = 3,

	/// <summary>
	/// A six-bit character from [a-zA-Z0-9._].
	/// </summary>
	Char6 = 4,

	/// <summary>
	/// A byte count followed by 32-bit aligned bytes.
	/// </summary>
	Blob = 5,
}
