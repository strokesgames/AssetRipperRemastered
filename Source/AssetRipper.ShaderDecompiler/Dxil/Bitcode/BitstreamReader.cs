namespace AssetRipper.ShaderDecompiler.Dxil.Bitcode;

/// <summary>
/// Reads the bit-level primitives of an LLVM bitstream: fixed-width fields, variable bit rate fields and 32-bit alignment.
/// </summary>
/// <remarks>
/// Bits are consumed from the least significant bit of each byte upwards, which is the order LLVM writes them in.
/// Every read is bounds checked, so truncated or malformed data throws a <see cref="DxilException"/>.
/// </remarks>
internal sealed class BitstreamReader
{
	private readonly byte[] data;
	private readonly long endBit;

	/// <summary>
	/// Creates a reader over <paramref name="data"/>.
	/// </summary>
	public BitstreamReader(byte[] data)
	{
		this.data = data;
		endBit = (long)data.Length * 8;
	}

	/// <summary>
	/// The current position in bits.
	/// </summary>
	public long Position { get; set; }

	/// <summary>
	/// Whether every bit has been read.
	/// </summary>
	public bool AtEnd => Position >= endBit;

	/// <summary>
	/// The total length in bits.
	/// </summary>
	public long Length => endBit;

	/// <summary>
	/// Reads a fixed-width field of up to 64 bits.
	/// </summary>
	public ulong Read(int width)
	{
		if (width is < 0 or > 64)
		{
			throw new DxilException($"Invalid bit field width {width}.");
		}
		if (width == 0)
		{
			return 0;
		}
		if (Position + width > endBit)
		{
			throw new DxilException($"Read of {width} bits at bit {Position} runs past the end of the {data.Length} byte bitstream.");
		}
		ulong result = 0;
		int written = 0;
		while (written < width)
		{
			int byteIndex = (int)(Position >> 3);
			int bitOffset = (int)(Position & 7);
			int take = Math.Min(8 - bitOffset, width - written);
			ulong bits = (ulong)((data[byteIndex] >> bitOffset) & ((1 << take) - 1));
			result |= bits << written;
			written += take;
			Position += take;
		}
		return result;
	}

	/// <summary>
	/// Reads a variable bit rate field made of <paramref name="width"/>-bit chunks, whose top bit says that another chunk follows.
	/// </summary>
	public ulong ReadVbr(int width)
	{
		if (width is < 2 or > 32)
		{
			throw new DxilException($"Invalid VBR chunk width {width}.");
		}
		ulong continuation = 1UL << (width - 1);
		ulong payloadMask = continuation - 1;
		ulong result = 0;
		int shift = 0;
		while (true)
		{
			ulong chunk = Read(width);
			if (shift < 64)
			{
				result |= (chunk & payloadMask) << shift;
			}
			if ((chunk & continuation) == 0)
			{
				return result;
			}
			shift += width - 1;
			if (shift > 70)
			{
				throw new DxilException("A VBR field is longer than 64 bits.");
			}
		}
	}

	/// <summary>
	/// Reads a VBR field that must fit in an <see cref="int"/>.
	/// </summary>
	public int ReadVbrInt(int width)
	{
		ulong value = ReadVbr(width);
		if (value > int.MaxValue)
		{
			throw new DxilException($"Value {value} at bit {Position} is too large.");
		}
		return (int)value;
	}

	/// <summary>
	/// Skips to the next multiple of 32 bits.
	/// </summary>
	public void AlignTo32Bits()
	{
		long aligned = (Position + 31) & ~31L;
		if (aligned > endBit)
		{
			throw new DxilException("Alignment runs past the end of the bitstream.");
		}
		Position = aligned;
	}

	/// <summary>
	/// Reads <paramref name="count"/> whole bytes at a byte-aligned position.
	/// </summary>
	public byte[] ReadBytes(int count)
	{
		if ((Position & 7) != 0)
		{
			throw new DxilException("Byte reads need a byte-aligned position.");
		}
		if (count < 0 || Position + (long)count * 8 > endBit)
		{
			throw new DxilException($"A blob of {count} bytes runs past the end of the bitstream.");
		}
		int start = (int)(Position >> 3);
		Position += (long)count * 8;
		return data.AsSpan(start, count).ToArray();
	}
}
