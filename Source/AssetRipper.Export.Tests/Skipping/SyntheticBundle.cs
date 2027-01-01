using AssetRipper.IO.Endian;
using K4os.Compression.LZ4;

namespace AssetRipper.Export.Tests.Skipping;

/// <summary>
/// Writes asset bundles, which tests can then damage.
/// </summary>
internal static class SyntheticBundle
{
	/// <summary>
	/// Writes a bundle whose files are compressed in blocks, like the file data.unity3d of a game.
	/// </summary>
	/// <param name="blockSize">The number of bytes in each block. The blocks do not end where the files end.</param>
	/// <param name="damagedBlock">The index of a block that cannot be unpacked, or -1.</param>
	/// <param name="files">The files.</param>
	public static byte[] CreateCompressed(int blockSize, int damagedBlock, params (string Name, byte[] Contents)[] files)
	{
		const int CompressionLz4 = 2;
		const int BlocksAndDirectoryInfoCombined = 0x40;

		byte[][] blocks = files.SelectMany(file => file.Contents).Chunk(blockSize).ToArray();
		byte[][] compressed = Array.ConvertAll(blocks, Compress);
		if (damagedBlock >= 0)
		{
			compressed[damagedBlock].AsSpan().Fill(0xFF);
		}

		byte[] metadata = Write(writer =>
		{
			writer.Write(new byte[16]);
			writer.Write(blocks.Length);
			for (int i = 0; i < blocks.Length; i++)
			{
				writer.Write((uint)blocks[i].Length);
				writer.Write((uint)compressed[i].Length);
				writer.Write((ushort)CompressionLz4);
			}
			writer.Write(files.Length);
			long offset = 0;
			foreach ((string name, byte[] contents) in files)
			{
				writer.Write(offset);
				writer.Write((long)contents.Length);
				writer.Write(0);
				writer.WriteStringZeroTerm(name);
				offset += contents.Length;
			}
		});
		return Write(writer =>
		{
			writer.WriteStringZeroTerm("UnityFS");
			writer.Write(6);
			writer.WriteStringZeroTerm("5.x.x");
			writer.WriteStringZeroTerm(SyntheticGame.Version.ToString());
			writer.Write(0L);
			writer.Write(metadata.Length);
			writer.Write(metadata.Length);
			writer.Write(BlocksAndDirectoryInfoCombined);
			writer.Write(metadata);
			foreach (byte[] block in compressed)
			{
				writer.Write(block);
			}
		});
	}

	/// <summary>
	/// Writes a bundle of an old Unity version, whose files are not compressed.
	/// </summary>
	public static byte[] CreateRaw(params (string Name, byte[] Contents)[] files)
	{
		byte[] directory = WriteDirectory(0);
		byte[] header = WriteHeader(0);
		return [.. WriteHeader(header.Length), .. WriteDirectory(directory.Length), .. files.SelectMany(file => file.Contents)];

		byte[] WriteHeader(int headerSize) => Align(Write(writer =>
		{
			writer.WriteStringZeroTerm("UnityRaw");
			writer.Write(1);
			writer.WriteStringZeroTerm("2.x.x");
			writer.WriteStringZeroTerm("2.5.0f5");
			writer.Write(0u);
			writer.Write(headerSize);
			writer.Write(1);
			writer.Write(0);
		}));

		byte[] WriteDirectory(int directorySize) => Align(Write(writer =>
		{
			writer.Write(files.Length);
			int offset = directorySize;
			foreach ((string name, byte[] contents) in files)
			{
				writer.WriteStringZeroTerm(name);
				writer.Write(offset);
				writer.Write(contents.Length);
				offset += contents.Length;
			}
		}));
	}

	private static byte[] Compress(byte[] block)
	{
		byte[] target = new byte[LZ4Codec.MaximumOutputSize(block.Length)];
		int length = LZ4Codec.Encode(block, target);
		return target[..length];
	}

	private static byte[] Align(byte[] data) => [.. data, .. new byte[(4 - data.Length % 4) % 4]];

	private static byte[] Write(Action<EndianWriter> write)
	{
		using MemoryStream stream = new();
		using (EndianWriter writer = new(stream, EndianType.BigEndian))
		{
			write(writer);
		}
		return stream.ToArray();
	}
}
