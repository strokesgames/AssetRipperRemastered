namespace AssetRipper.ShaderDecompiler.Dxil.Bitcode;

/// <summary>
/// Reads an LLVM bitstream into a tree of blocks and records.
/// </summary>
/// <remarks>
/// <para>
/// The parser knows the container format only: blocks, abbreviation definitions (including the BLOCKINFO block that
/// defines abbreviations for other block kinds), abbreviated and unabbreviated records. What the records mean is left
/// to <see cref="Llvm.LlvmModuleReader"/>.
/// </para>
/// <para>
/// The stream starts with the 'BC' 0xC0DE magic. The bitcode wrapper header some tools add is accepted as well.
/// </para>
/// </remarks>
internal static class BitcodeParser
{
	/// <summary>
	/// The identifier of the BLOCKINFO block.
	/// </summary>
	public const uint BlockInfoBlockId = 0;

	private const ulong EndBlock = 0;
	private const ulong EnterSubblock = 1;
	private const ulong DefineAbbreviation = 2;
	private const ulong UnabbreviatedRecord = 3;
	private const int FirstApplicationAbbreviation = 4;
	private const uint SetBlockIdCode = 1;
	private const int MaxDepth = 64;
	private const uint WrapperMagic = 0x0B17C0DE;

	/// <summary>
	/// Parses the top-level blocks of <paramref name="bitcode"/>.
	/// </summary>
	/// <exception cref="DxilException">The data is not a valid bitstream.</exception>
	public static List<BitcodeBlock> Parse(byte[] bitcode)
	{
		byte[] data = Unwrap(bitcode);
		if (data.Length < 4 || data[0] != 'B' || data[1] != 'C' || data[2] != 0xC0 || data[3] != 0xDE)
		{
			throw new DxilException("The data does not start with the LLVM bitcode magic.");
		}
		BitstreamReader reader = new(data);
		reader.Position = 32;
		Dictionary<uint, List<BitcodeAbbreviation>> blockInfo = [];
		List<BitcodeBlock> blocks = [];
		while (reader.Length - reader.Position >= 32)
		{
			ulong abbreviationId = reader.Read(2);
			if (abbreviationId == EndBlock)
			{
				// Padding after the last block.
				break;
			}
			if (abbreviationId != EnterSubblock)
			{
				throw new DxilException($"Unexpected abbreviation {abbreviationId} at the top level of the bitstream.");
			}
			blocks.Add(ReadBlock(reader, blockInfo, 0));
		}
		return blocks;
	}

	private static byte[] Unwrap(byte[] data)
	{
		if (data.Length >= 20 && BitConverter.ToUInt32(data, 0) == WrapperMagic)
		{
			uint offset = BitConverter.ToUInt32(data, 8);
			uint size = BitConverter.ToUInt32(data, 12);
			if (offset > (uint)data.Length || size > (uint)data.Length - offset)
			{
				throw new DxilException("The bitcode wrapper header points outside the data.");
			}
			return data.AsSpan((int)offset, (int)size).ToArray();
		}
		return data;
	}

	private static BitcodeBlock ReadBlock(BitstreamReader reader, Dictionary<uint, List<BitcodeAbbreviation>> blockInfo, int depth)
	{
		if (depth > MaxDepth)
		{
			throw new DxilException("Bitcode blocks are nested too deeply.");
		}
		uint blockId = (uint)reader.ReadVbrInt(8);
		int abbreviationWidth = reader.ReadVbrInt(4);
		if (abbreviationWidth is < 2 or > 32)
		{
			throw new DxilException($"Block {blockId} has an invalid abbreviation width {abbreviationWidth}.");
		}
		reader.AlignTo32Bits();
		long wordCount = (long)reader.Read(32);
		long end = reader.Position + wordCount * 32;
		if (end > reader.Length)
		{
			throw new DxilException($"Block {blockId} is longer than the bitstream.");
		}

		BitcodeBlock block = new(blockId);
		List<BitcodeAbbreviation> abbreviations = blockInfo.TryGetValue(blockId, out List<BitcodeAbbreviation>? inherited) ? [.. inherited] : [];
		uint? blockInfoTarget = null;
		while (true)
		{
			if (reader.Position >= end)
			{
				throw new DxilException($"Block {blockId} has no end marker.");
			}
			ulong abbreviationId = reader.Read(abbreviationWidth);
			switch (abbreviationId)
			{
				case EndBlock:
					reader.AlignTo32Bits();
					reader.Position = end;
					return block;
				case EnterSubblock:
					block.Items.Add(ReadBlock(reader, blockInfo, depth + 1));
					break;
				case DefineAbbreviation:
					{
						BitcodeAbbreviation abbreviation = ReadAbbreviation(reader);
						if (blockId == BlockInfoBlockId)
						{
							if (blockInfoTarget is not { } target)
							{
								throw new DxilException("BLOCKINFO defines an abbreviation before SETBID.");
							}
							if (!blockInfo.TryGetValue(target, out List<BitcodeAbbreviation>? list))
							{
								list = [];
								blockInfo.Add(target, list);
							}
							list.Add(abbreviation);
						}
						else
						{
							abbreviations.Add(abbreviation);
						}
					}
					break;
				case UnabbreviatedRecord:
					{
						uint code = (uint)reader.ReadVbrInt(6);
						int count = reader.ReadVbrInt(6);
						if ((long)count * 6 > end - reader.Position)
						{
							throw new DxilException($"Record {code} in block {blockId} has too many operands.");
						}
						ulong[] operands = new ulong[count];
						for (int i = 0; i < count; i++)
						{
							operands[i] = reader.ReadVbr(6);
						}
						BitcodeRecord record = new(code, operands, null);
						if (blockId == BlockInfoBlockId && code == SetBlockIdCode && operands.Length > 0)
						{
							blockInfoTarget = (uint)operands[0];
						}
						block.Items.Add(record);
					}
					break;
				default:
					{
						long index = (long)abbreviationId - FirstApplicationAbbreviation;
						if (index >= abbreviations.Count)
						{
							throw new DxilException($"Block {blockId} uses undefined abbreviation {abbreviationId}.");
						}
						block.Items.Add(ReadAbbreviatedRecord(reader, abbreviations[(int)index], end));
					}
					break;
			}
		}
	}

	private static BitcodeAbbreviation ReadAbbreviation(BitstreamReader reader)
	{
		int count = reader.ReadVbrInt(5);
		List<BitcodeAbbreviationOperand> operands = new(Math.Min(count, 64));
		for (int i = 0; i < count; i++)
		{
			bool isLiteral = reader.Read(1) != 0;
			if (isLiteral)
			{
				operands.Add(new BitcodeAbbreviationOperand(BitcodeEncoding.Literal, reader.ReadVbr(8)));
				continue;
			}
			BitcodeEncoding encoding = (BitcodeEncoding)reader.Read(3);
			switch (encoding)
			{
				case BitcodeEncoding.Fixed:
				case BitcodeEncoding.Vbr:
					{
						ulong width = reader.ReadVbr(5);
						if (width > 64 || (encoding == BitcodeEncoding.Vbr && width > 32))
						{
							throw new DxilException($"Abbreviation field width {width} is too large.");
						}
						// A zero-width field always reads as zero, which LLVM also turns into a literal.
						operands.Add(width == 0
							? new BitcodeAbbreviationOperand(BitcodeEncoding.Literal, 0)
							: new BitcodeAbbreviationOperand(encoding, width));
					}
					break;
				case BitcodeEncoding.Array:
				case BitcodeEncoding.Char6:
				case BitcodeEncoding.Blob:
					operands.Add(new BitcodeAbbreviationOperand(encoding, 0));
					break;
				default:
					throw new DxilException($"Unknown abbreviation encoding {(int)encoding}.");
			}
		}
		return new BitcodeAbbreviation(operands);
	}

	private static BitcodeRecord ReadAbbreviatedRecord(BitstreamReader reader, BitcodeAbbreviation abbreviation, long end)
	{
		List<ulong> values = [];
		byte[]? blob = null;
		IReadOnlyList<BitcodeAbbreviationOperand> operands = abbreviation.Operands;
		for (int i = 0; i < operands.Count; i++)
		{
			BitcodeAbbreviationOperand operand = operands[i];
			switch (operand.Encoding)
			{
				case BitcodeEncoding.Array:
					{
						if (i + 1 >= operands.Count)
						{
							throw new DxilException("An array abbreviation field has no element encoding.");
						}
						BitcodeAbbreviationOperand element = operands[++i];
						int count = reader.ReadVbrInt(6);
						if (count > end - reader.Position)
						{
							throw new DxilException("An array in a record is longer than its block.");
						}
						for (int n = 0; n < count; n++)
						{
							values.Add(ReadScalar(reader, element));
						}
					}
					break;
				case BitcodeEncoding.Blob:
					{
						int length = reader.ReadVbrInt(6);
						reader.AlignTo32Bits();
						blob = reader.ReadBytes(length);
						reader.AlignTo32Bits();
					}
					break;
				default:
					values.Add(ReadScalar(reader, operand));
					break;
			}
		}
		if (values.Count == 0)
		{
			throw new DxilException("An abbreviated record has no code.");
		}
		return new BitcodeRecord((uint)values[0], values.Skip(1).ToArray(), blob);
	}

	private static ulong ReadScalar(BitstreamReader reader, BitcodeAbbreviationOperand operand)
	{
		return operand.Encoding switch
		{
			BitcodeEncoding.Literal => operand.Value,
			BitcodeEncoding.Fixed => reader.Read((int)operand.Value),
			BitcodeEncoding.Vbr => reader.ReadVbr((int)operand.Value),
			BitcodeEncoding.Char6 => DecodeChar6(reader.Read(6)),
			_ => throw new DxilException($"Encoding {operand.Encoding} cannot be an array element."),
		};
	}

	/// <summary>
	/// Decodes a six-bit character: a-z, A-Z, 0-9, '.' and '_'.
	/// </summary>
	public static ulong DecodeChar6(ulong value)
	{
		return value switch
		{
			< 26 => 'a' + value,
			< 52 => 'A' + (value - 26),
			< 62 => '0' + (value - 52),
			62 => '.',
			_ => '_',
		};
	}
}
