namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emulation;

/// <summary>
/// The flags of the processor with the numbers that they have in its register.
/// </summary>
[Flags]
internal enum ProcessorFlags
{
	/// <summary>
	/// No flag.
	/// </summary>
	None = 0,

	/// <summary>
	/// The result was too large for a number without a sign.
	/// </summary>
	Carry = 0x1,

	/// <summary>
	/// The lowest byte of the result has an even number of ones.
	/// </summary>
	Parity = 0x4,

	/// <summary>
	/// The lowest four bits were too small for the result.
	/// </summary>
	Adjust = 0x10,

	/// <summary>
	/// The result is zero.
	/// </summary>
	Zero = 0x40,

	/// <summary>
	/// The highest bit of the result is one.
	/// </summary>
	Sign = 0x80,

	/// <summary>
	/// The result was too large for a number with a sign.
	/// </summary>
	Overflow = 0x800,

	/// <summary>
	/// The three flags that describe a result.
	/// </summary>
	OfResult = Parity | Zero | Sign,

	/// <summary>
	/// All flags that calculations set.
	/// </summary>
	All = Carry | Parity | Adjust | Zero | Sign | Overflow,
}
