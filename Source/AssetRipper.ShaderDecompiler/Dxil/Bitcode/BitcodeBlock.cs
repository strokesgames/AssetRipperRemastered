namespace AssetRipper.ShaderDecompiler.Dxil.Bitcode;

/// <summary>
/// One block of an LLVM bitstream with its records and nested blocks in file order.
/// </summary>
internal sealed class BitcodeBlock
{
	/// <summary>
	/// Creates an empty block.
	/// </summary>
	/// <param name="id">The block identifier, such as 8 for a module.</param>
	public BitcodeBlock(uint id)
	{
		Id = id;
	}

	/// <summary>
	/// The block identifier.
	/// </summary>
	public uint Id { get; }

	/// <summary>
	/// The records and nested blocks in the order they appear. Each item is a <see cref="BitcodeRecord"/> or a <see cref="BitcodeBlock"/>.
	/// </summary>
	public List<object> Items { get; } = [];

	/// <summary>
	/// The records of this block.
	/// </summary>
	public IEnumerable<BitcodeRecord> Records => Items.OfType<BitcodeRecord>();

	/// <summary>
	/// The blocks nested directly in this block.
	/// </summary>
	public IEnumerable<BitcodeBlock> Blocks => Items.OfType<BitcodeBlock>();
}

/// <summary>
/// One record: a code and its operands, plus the bytes of a blob field.
/// </summary>
/// <param name="Code">The record code.</param>
/// <param name="Operands">The operands after the code.</param>
/// <param name="Blob">The bytes of a blob field, or null.</param>
internal sealed record class BitcodeRecord(uint Code, ulong[] Operands, byte[]? Blob)
{
	/// <summary>
	/// The operand at <paramref name="index"/>, or <paramref name="fallback"/> when the record is shorter.
	/// </summary>
	public ulong Get(int index, ulong fallback = 0)
	{
		return index < Operands.Length ? Operands[index] : fallback;
	}

	/// <summary>
	/// The operands from <paramref name="start"/> on as text, one character per operand.
	/// </summary>
	public string GetString(int start = 0)
	{
		if (start >= Operands.Length)
		{
			return string.Empty;
		}
		char[] chars = new char[Operands.Length - start];
		for (int i = 0; i < chars.Length; i++)
		{
			chars[i] = (char)(Operands[start + i] & 0xFF);
		}
		return new string(chars);
	}
}
