using System.Buffers.Binary;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Dxil;

/// <summary>
/// Writes LLVM bitstreams for tests: fixed and VBR fields, blocks with their length words, abbreviation definitions and
/// unabbreviated records.
/// </summary>
internal sealed class BitcodeWriter
{
	private readonly List<byte> bytes = [];
	private readonly Stack<(int LengthOffset, int OuterWidth)> blocks = new();
	private ulong pending;
	private int pendingCount;

	/// <summary>
	/// The abbreviation id width of the current block.
	/// </summary>
	public int AbbreviationWidth { get; private set; } = 2;

	/// <summary>
	/// Writes the 'BC' 0xC0DE magic.
	/// </summary>
	public BitcodeWriter Magic()
	{
		Emit('B', 8);
		Emit('C', 8);
		Emit(0xC0, 8);
		Emit(0xDE, 8);
		return this;
	}

	/// <summary>
	/// Writes a fixed-width field, least significant bit first.
	/// </summary>
	public void Emit(ulong value, int width)
	{
		while (width > 0)
		{
			int take = Math.Min(width, 32);
			ulong part = take == 64 ? value : value & ((1UL << take) - 1);
			pending |= part << pendingCount;
			pendingCount += take;
			while (pendingCount >= 8)
			{
				bytes.Add((byte)(pending & 0xFF));
				pending >>= 8;
				pendingCount -= 8;
			}
			value = take == 64 ? 0 : value >> take;
			width -= take;
		}
	}

	/// <summary>
	/// Writes a variable bit rate field.
	/// </summary>
	public void EmitVbr(ulong value, int width)
	{
		ulong limit = 1UL << (width - 1);
		while (value >= limit)
		{
			Emit((value & (limit - 1)) | limit, width);
			value >>= width - 1;
		}
		Emit(value, width);
	}

	/// <summary>
	/// Pads with zero bits to a multiple of 32 bits.
	/// </summary>
	public void Align32()
	{
		int position = bytes.Count * 8 + pendingCount;
		int padding = (32 - position % 32) % 32;
		Emit(0, padding);
	}

	/// <summary>
	/// Starts a block; its length is written by <see cref="ExitBlock"/>.
	/// </summary>
	public void EnterBlock(uint id, int width = 4)
	{
		Emit(1, AbbreviationWidth);
		EmitVbr(id, 8);
		EmitVbr((ulong)width, 4);
		Align32();
		blocks.Push((bytes.Count, AbbreviationWidth));
		Emit(0, 32);
		AbbreviationWidth = width;
	}

	/// <summary>
	/// Ends the current block and fills in its length.
	/// </summary>
	public void ExitBlock()
	{
		Emit(0, AbbreviationWidth);
		Align32();
		(int lengthOffset, int outerWidth) = blocks.Pop();
		int words = (bytes.Count - lengthOffset - 4) / 4;
		byte[] length = new byte[4];
		BinaryPrimitives.WriteInt32LittleEndian(length, words);
		for (int i = 0; i < 4; i++)
		{
			bytes[lengthOffset + i] = length[i];
		}
		AbbreviationWidth = outerWidth;
	}

	/// <summary>
	/// Writes an unabbreviated record.
	/// </summary>
	public void Record(uint code, params ulong[] operands)
	{
		Emit(3, AbbreviationWidth);
		EmitVbr(code, 6);
		EmitVbr((ulong)operands.Length, 6);
		foreach (ulong operand in operands)
		{
			EmitVbr(operand, 6);
		}
	}

	/// <summary>
	/// Writes an unabbreviated record whose operands after <paramref name="prefix"/> are the characters of <paramref name="text"/>.
	/// </summary>
	public void StringRecord(uint code, string text, params ulong[] prefix)
	{
		Record(code, [.. prefix, .. text.Select(c => (ulong)c)]);
	}

	/// <summary>
	/// Writes an abbreviation definition: each operand is a literal (encoding 0) or an encoding with an optional width.
	/// </summary>
	public void DefineAbbreviation(params (int Encoding, ulong Value)[] operands)
	{
		Emit(2, AbbreviationWidth);
		EmitVbr((ulong)operands.Length, 5);
		foreach ((int encoding, ulong value) in operands)
		{
			if (encoding == 0)
			{
				Emit(1, 1);
				EmitVbr(value, 8);
				continue;
			}
			Emit(0, 1);
			Emit((ulong)encoding, 3);
			if (encoding is 1 or 2)
			{
				EmitVbr(value, 5);
			}
		}
	}

	/// <summary>
	/// The bytes written so far, padded to a whole byte.
	/// </summary>
	public byte[] ToArray()
	{
		List<byte> result = [.. bytes];
		if (pendingCount > 0)
		{
			result.Add((byte)pending);
		}
		return [.. result];
	}
}
