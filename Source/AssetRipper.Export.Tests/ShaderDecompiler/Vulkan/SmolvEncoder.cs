using AssetRipper.ShaderDecompiler.Vulkan;
using System.Buffers.Binary;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Vulkan;

/// <summary>
/// Encodes SPIR-V as SMOL-V version 1, following the reference encoder of smol-v by Aras Pranckevicius (MIT, see
/// Licenses/Smolv.md), so that the decoder can be tested on modules built in the test.
/// </summary>
internal static class SmolvEncoder
{
	private const int OpDecorate = 71;
	private const int OpMemberDecorate = 72;
	private const int OpLoad = 61;
	private const int OpAccessChain = 65;
	private const int OpVectorShuffle = 79;
	private const int OpVectorShuffleCompact = 13;
	private const uint DecorationOffset = 35;

	public static byte[] Encode(uint[] words)
	{
		List<byte> output = [];
		Write4(output, SmolvDecoder.SmolvMagic);
		Write4(output, (words[1] & 0x00FFFFFF) | (1u << 24));
		Write4(output, words[2]);
		Write4(output, words[3]);
		Write4(output, words[4]);
		Write4(output, (uint)(words.Length * 4));

		uint previousResult = 0;
		uint previousDecorate = 0;
		int position = 5;
		while (position < words.Length)
		{
			int length = (int)(words[position] >> 16);
			int op = (int)(words[position] & 0xFFFF);
			uint swizzle = 0;
			if (op == OpVectorShuffle && length <= 9)
			{
				uint[] components = [.. Enumerable.Range(5, 4).Select(i => i < length ? words[position + i] : 0u)];
				if (components.All(c => c < 4))
				{
					op = OpVectorShuffleCompact;
					swizzle = (components[0] << 6) | (components[1] << 4) | (components[2] << 2) | components[3];
				}
			}
			WriteLengthOp(output, length, op);

			byte flags = SpirvOpInfo.GetSmolvFlags(op == OpVectorShuffleCompact ? OpVectorShuffle : op);
			int index = 1;
			if ((flags & 2) != 0)
			{
				WriteVarint(output, words[position + index++]);
			}
			if ((flags & 1) != 0)
			{
				uint value = words[position + index++];
				WriteVarint(output, ZigZagEncode(unchecked(value - previousResult)));
				previousResult = value;
			}
			if (op is OpDecorate or OpMemberDecorate)
			{
				uint value = words[position + index++];
				WriteVarint(output, ZigZagEncode(unchecked(value - previousDecorate)));
				previousDecorate = value;
			}
			if (op == OpMemberDecorate)
			{
				position = EncodeMemberDecorations(output, words, position);
				continue;
			}
			int relativeCount = (flags >> 2) & 0xF;
			for (int i = 0; i < relativeCount && index < length; i++, index++)
			{
				WriteVarint(output, ZigZagEncode(unchecked(previousResult - words[position + index])));
			}
			if (op == OpVectorShuffleCompact)
			{
				output.Add((byte)swizzle);
			}
			else if ((flags & 0x40) != 0)
			{
				for (; index < length; index++)
				{
					WriteVarint(output, words[position + index]);
				}
			}
			else
			{
				for (; index < length; index++)
				{
					Write4(output, words[position + index]);
				}
			}
			position += length;
		}
		return [.. output];
	}

	/// <summary>
	/// Encodes a run of member decorations of the same struct as one group.
	/// </summary>
	private static int EncodeMemberDecorations(List<byte> output, uint[] words, int position)
	{
		uint structType = words[position + 1];
		int countPosition = output.Count;
		output.Add(0);
		int count = 0;
		uint previousIndex = 0;
		uint previousOffset = 0;
		while (position < words.Length && count < 255)
		{
			int length = (int)(words[position] >> 16);
			if ((words[position] & 0xFFFF) != OpMemberDecorate || words[position + 1] != structType)
			{
				break;
			}
			uint member = words[position + 2];
			WriteVarint(output, unchecked(member - previousIndex));
			previousIndex = member;
			uint decoration = words[position + 3];
			WriteVarint(output, decoration);
			int extra = decoration == 0 || decoration is >= 2 and <= 5 ? 0 : decoration is >= 29 and <= 37 ? 1 : -1;
			if (extra < 0)
			{
				WriteVarint(output, (uint)(length - 4));
			}
			if (decoration == DecorationOffset)
			{
				WriteVarint(output, unchecked(words[position + 4] - previousOffset));
				previousOffset = words[position + 4];
			}
			else
			{
				for (int i = 4; i < length; i++)
				{
					WriteVarint(output, words[position + i]);
				}
			}
			position += length;
			count++;
		}
		output[countPosition] = (byte)count;
		return position;
	}

	private static void WriteLengthOp(List<byte> output, int length, int op)
	{
		length--;
		if (op is OpVectorShuffle or OpVectorShuffleCompact)
		{
			length -= 4;
		}
		else if (op == OpDecorate)
		{
			length -= 2;
		}
		else if (op is OpLoad or OpAccessChain)
		{
			length -= 3;
		}
		int remapped = RemapOp(op);
		uint value = (uint)(((length >> 4) << 20) | ((remapped >> 4) << 8) | ((length & 0xF) << 4) | (remapped & 0xF));
		WriteVarint(output, value);
	}

	private static int RemapOp(int op)
	{
		(int, int)[] pairs = [(71, 0), (61, 1), (62, 2), (65, 3), (79, 4), (72, 7), (248, 8), (59, 9), (133, 10), (129, 11), (32, 14), (127, 15)];
		foreach ((int a, int b) in pairs)
		{
			if (op == a)
			{
				return b;
			}
			if (op == b)
			{
				return a;
			}
		}
		return op;
	}

	private static uint ZigZagEncode(uint value)
	{
		int signed = unchecked((int)value);
		return unchecked((uint)((signed << 1) ^ (signed >> 31)));
	}

	private static void WriteVarint(List<byte> output, uint value)
	{
		while (value > 0x7F)
		{
			output.Add((byte)((value & 0x7F) | 0x80));
			value >>= 7;
		}
		output.Add((byte)value);
	}

	private static void Write4(List<byte> output, uint value)
	{
		Span<byte> bytes = stackalloc byte[4];
		BinaryPrimitives.WriteUInt32LittleEndian(bytes, value);
		output.AddRange(bytes.ToArray());
	}
}
