using System.Buffers.Binary;

namespace AssetRipper.ShaderDecompiler.Vulkan;

/// <summary>
/// Decodes SMOL-V, the compressed SPIR-V encoding Unity stores Vulkan programs in, back to SPIR-V words.
/// </summary>
/// <remarks>
/// <para>
/// This follows the reference decoder of smol-v by Aras Pranckevicius (MIT, see Licenses/Smolv.md), format versions 0 and 1.
/// Every instruction is stored as a varint of its length and opcode, with the most common opcodes swapped to small numbers;
/// type ids are varints, result ids are zigzag deltas from the previous result, ids that follow the result are deltas from it,
/// decorations are deltas from the previous decorated id and member offsets are deltas from the previous member, and short
/// vector shuffles keep their swizzle in one byte.
/// </para>
/// <para>
/// The decoder never trusts the input: every read is bounds checked, and the output must have exactly the size the header
/// announces, otherwise a <see cref="SpirvException"/> is thrown.
/// </para>
/// </remarks>
internal static class SmolvDecoder
{
	/// <summary>
	/// The first word of a SMOL-V stream, "SMOL" in little-endian order.
	/// </summary>
	public const uint SmolvMagic = 0x534D4F4C;

	/// <summary>
	/// The first word of a SPIR-V module.
	/// </summary>
	public const uint SpirvMagic = 0x07230203;

	private const int HeaderSize = 24;
	private const int OpDecorate = 71;
	private const int OpMemberDecorate = 72;
	private const int OpLoad = 61;
	private const int OpAccessChain = 65;
	private const int OpVectorShuffle = 79;
	private const int OpVectorShuffleCompact = 13;
	private const int DecorationOffset = 35;
	private const int KnownOpsCountVersion0 = 331;
	private const int KnownOpsCountVersion1 = 367;

	/// <summary>
	/// Whether <paramref name="data"/> starts with the SMOL-V magic.
	/// </summary>
	public static bool IsSmolv(ReadOnlySpan<byte> data)
	{
		return data.Length >= 4 && BinaryPrimitives.ReadUInt32LittleEndian(data) == SmolvMagic;
	}

	/// <summary>
	/// Decodes a SMOL-V stream to SPIR-V words.
	/// </summary>
	/// <exception cref="SpirvException">The stream is not SMOL-V, has an unknown version or is damaged.</exception>
	public static uint[] Decode(ReadOnlySpan<byte> data)
	{
		if (data.Length < HeaderSize || !IsSmolv(data))
		{
			throw new SpirvException("The data is not a SMOL-V stream.");
		}
		uint versionWord = BinaryPrimitives.ReadUInt32LittleEndian(data[4..]);
		int smolvVersion = (int)(versionWord >> 24);
		if (smolvVersion > 1)
		{
			throw new SpirvException($"SMOL-V version {smolvVersion} is not supported.");
		}
		uint decodedSize = BinaryPrimitives.ReadUInt32LittleEndian(data[20..]);
		if (decodedSize < 20 || (decodedSize & 3) != 0 || decodedSize > 64 * 1024 * 1024)
		{
			throw new SpirvException($"The SMOL-V header announces an invalid size of {decodedSize} bytes.");
		}

		uint[] output = new uint[decodedSize / 4];
		int outputPosition = 0;
		output[outputPosition++] = SpirvMagic;
		output[outputPosition++] = versionWord & 0x00FFFFFF;
		output[outputPosition++] = BinaryPrimitives.ReadUInt32LittleEndian(data[8..]);
		output[outputPosition++] = BinaryPrimitives.ReadUInt32LittleEndian(data[12..]);
		output[outputPosition++] = BinaryPrimitives.ReadUInt32LittleEndian(data[16..]);

		bool beforeZeroVersion = smolvVersion == 0;
		int knownOpsCount = beforeZeroVersion ? KnownOpsCountVersion0 : KnownOpsCountVersion1;
		int position = HeaderSize;
		uint previousResult = 0;
		uint previousDecorate = 0;

		while (position < data.Length)
		{
			uint lengthAndOp = ReadVarint(data, ref position);
			int op = (int)(((lengthAndOp >> 4) & 0xFFF0) | (lengthAndOp & 0xF));
			int length = (int)(((lengthAndOp >> 20) << 4) | ((lengthAndOp >> 4) & 0xF));
			op = RemapOp(op);
			length = DecodeLength(op, length);

			bool wasSwizzle = op == OpVectorShuffleCompact;
			if (wasSwizzle)
			{
				op = OpVectorShuffle;
			}
			Write(output, ref outputPosition, unchecked((uint)((length << 16) | op)));
			int wordIndex = 1;

			byte flags = op < knownOpsCount ? SpirvOpInfo.GetSmolvFlags(op) : (byte)0;
			if ((flags & 2) != 0)
			{
				Write(output, ref outputPosition, ReadVarint(data, ref position));
				wordIndex++;
			}
			if ((flags & 1) != 0)
			{
				previousResult = unchecked(previousResult + ZigZagDecode(ReadVarint(data, ref position)));
				Write(output, ref outputPosition, previousResult);
				wordIndex++;
			}

			if (op is OpDecorate or OpMemberDecorate)
			{
				uint delta = ReadVarint(data, ref position);
				previousDecorate = unchecked(previousDecorate + (beforeZeroVersion ? delta : ZigZagDecode(delta)));
				Write(output, ref outputPosition, previousDecorate);
				wordIndex++;
			}

			if (op == OpMemberDecorate && !beforeZeroVersion)
			{
				DecodeMemberDecorations(data, ref position, output, ref outputPosition, op, previousDecorate);
				continue;
			}

			int relativeCount = (flags >> 2) & 0xF;
			bool zigZag = !beforeZeroVersion || op is 224 or 225 or 246 or 247 or 249 or 250 or 329;
			for (int i = 0; i < relativeCount && wordIndex < length; i++, wordIndex++)
			{
				uint value = ReadVarint(data, ref position);
				if (zigZag)
				{
					value = ZigZagDecode(value);
				}
				Write(output, ref outputPosition, unchecked(previousResult - value));
			}

			if (wasSwizzle && length <= 9)
			{
				if (position >= data.Length)
				{
					throw new SpirvException("The SMOL-V stream ends inside a vector shuffle.");
				}
				uint swizzle = data[position++];
				for (int shift = 6, minimum = 5; minimum < length; shift -= 2, minimum++)
				{
					Write(output, ref outputPosition, (swizzle >> shift) & 3);
				}
			}
			else if ((flags & 0x40) != 0)
			{
				for (; wordIndex < length; wordIndex++)
				{
					Write(output, ref outputPosition, ReadVarint(data, ref position));
				}
			}
			else
			{
				for (; wordIndex < length; wordIndex++)
				{
					if (position + 4 > data.Length)
					{
						throw new SpirvException("The SMOL-V stream ends inside an instruction.");
					}
					Write(output, ref outputPosition, BinaryPrimitives.ReadUInt32LittleEndian(data[position..]));
					position += 4;
				}
			}
		}

		if (outputPosition != output.Length)
		{
			throw new SpirvException($"The decoded SPIR-V has {outputPosition * 4} bytes, but the SMOL-V header announces {output.Length * 4}.");
		}
		return output;
	}

	private static void DecodeMemberDecorations(ReadOnlySpan<byte> data, ref int position, uint[] output, ref int outputPosition, int op, uint target)
	{
		if (position >= data.Length)
		{
			throw new SpirvException("The SMOL-V stream ends inside a member decoration.");
		}
		int count = data[position++];
		uint previousIndex = 0;
		uint previousOffset = 0;
		for (int m = 0; m < count; m++)
		{
			uint memberIndex = unchecked(ReadVarint(data, ref position) + previousIndex);
			previousIndex = memberIndex;
			uint decoration = ReadVarint(data, ref position);
			int extraOperands = DecorationExtraOperands(decoration);
			int memberLength;
			if (extraOperands < 0)
			{
				memberLength = checked((int)ReadVarint(data, ref position) + 4);
			}
			else
			{
				memberLength = 4 + extraOperands;
			}

			// The first member decoration reuses the instruction word and target written by the caller.
			if (m != 0)
			{
				Write(output, ref outputPosition, unchecked((uint)((memberLength << 16) | op)));
				Write(output, ref outputPosition, target);
			}
			Write(output, ref outputPosition, memberIndex);
			Write(output, ref outputPosition, decoration);
			if (decoration == DecorationOffset)
			{
				if (memberLength != 5)
				{
					throw new SpirvException("A SMOL-V offset member decoration has the wrong length.");
				}
				uint offset = unchecked(ReadVarint(data, ref position) + previousOffset);
				Write(output, ref outputPosition, offset);
				previousOffset = offset;
			}
			else
			{
				for (int i = 4; i < memberLength; i++)
				{
					Write(output, ref outputPosition, ReadVarint(data, ref position));
				}
			}
		}
	}

	/// <summary>
	/// The number of literal operands of a member decoration, or -1 when the stream stores the length.
	/// </summary>
	private static int DecorationExtraOperands(uint decoration)
	{
		if (decoration == 0 || decoration is >= 2 and <= 5)
		{
			return 0;
		}
		if (decoration is >= 29 and <= 37)
		{
			return 1;
		}
		return -1;
	}

	/// <summary>
	/// Undoes the swap of frequent opcodes with rare low-numbered ones.
	/// </summary>
	private static int RemapOp(int op)
	{
		return op switch
		{
			71 => 0,
			0 => 71,
			61 => 1,
			1 => 61,
			62 => 2,
			2 => 62,
			65 => 3,
			3 => 65,
			79 => 4,
			4 => 79,
			72 => 7,
			7 => 72,
			248 => 8,
			8 => 248,
			59 => 9,
			9 => 59,
			133 => 10,
			10 => 133,
			129 => 11,
			11 => 129,
			32 => 14,
			14 => 32,
			127 => 15,
			15 => 127,
			_ => op,
		};
	}

	/// <summary>
	/// The SPIR-V word count from the stored length, which leaves out the words every instance of some opcodes has.
	/// </summary>
	private static int DecodeLength(int op, int length)
	{
		length++;
		if (op is OpVectorShuffle or OpVectorShuffleCompact)
		{
			length += 4;
		}
		else if (op == OpDecorate)
		{
			length += 2;
		}
		else if (op is OpLoad or OpAccessChain)
		{
			length += 3;
		}
		return length;
	}

	private static uint ZigZagDecode(uint value)
	{
		return (value & 1) != 0 ? ~(value >> 1) : value >> 1;
	}

	private static uint ReadVarint(ReadOnlySpan<byte> data, ref int position)
	{
		uint result = 0;
		for (int shift = 0; shift < 35; shift += 7)
		{
			if (position >= data.Length)
			{
				throw new SpirvException("The SMOL-V stream ends inside a varint.");
			}
			byte b = data[position++];
			result |= unchecked((uint)(b & 0x7F) << shift);
			if ((b & 0x80) == 0)
			{
				return result;
			}
		}
		throw new SpirvException("A SMOL-V varint is longer than five bytes.");
	}

	private static void Write(uint[] output, ref int position, uint value)
	{
		if (position >= output.Length)
		{
			throw new SpirvException("The decoded SPIR-V is larger than the SMOL-V header announces.");
		}
		output[position++] = value;
	}
}
