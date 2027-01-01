namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emulation;

/// <summary>
/// Where an operand of a machine instruction is.
/// </summary>
internal enum OperandPlace
{
	/// <summary>
	/// There is no such operand.
	/// </summary>
	None,

	/// <summary>
	/// A register for whole numbers.
	/// </summary>
	Register,

	/// <summary>
	/// One of the registers with 16 bytes.
	/// </summary>
	Vector,

	/// <summary>
	/// The memory.
	/// </summary>
	Memory,

	/// <summary>
	/// The instruction itself.
	/// </summary>
	Constant,
}

/// <summary>
/// An operand of a machine instruction.
/// </summary>
/// <param name="Place">Where it is.</param>
/// <param name="Number">The number of the register, or of the first register of the address, which is -1 if there is none.</param>
/// <param name="Size">The number of bytes.</param>
/// <param name="IsHigh">Whether it is the second lowest byte of the register.</param>
/// <param name="Index">The number of the register in the address that is multiplied, or -1.</param>
/// <param name="Scale">The factor for it.</param>
/// <param name="Value">The constant, or the constant part of the address.</param>
/// <param name="IsThread">Whether the address is relative to the data of the thread.</param>
/// <param name="IsShort">Whether only the lowest 4 bytes of the address count.</param>
internal readonly record struct MachineOperand(OperandPlace Place, int Number, int Size, bool IsHigh, int Index, int Scale, ulong Value, bool IsThread, bool IsShort = false);
