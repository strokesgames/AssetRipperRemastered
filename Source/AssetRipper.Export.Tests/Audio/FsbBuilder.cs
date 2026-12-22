using Fmod5Sharp.FmodTypes;

namespace AssetRipper.Export.Tests.Audio;

/// <summary>
/// Builds small FSB5 sound banks, which is how a player stores the data of an audio clip.
/// </summary>
internal static class FsbBuilder
{
	/// <summary>
	/// The frequency of every built bank, which the sample header stores as an index of 8.
	/// </summary>
	public const int Frequency = 44100;

	private const int FrequencyIndex = 8;

	/// <summary>
	/// The type of the chunk that holds a channel count without an index of its own.
	/// </summary>
	private const uint ChannelsChunk = 1;

	/// <summary>
	/// The type of the chunk that holds the decoder coefficients of GCADPCM.
	/// </summary>
	private const uint CoefficientsChunk = 7;

	/// <summary>
	/// The size of the coefficients of one channel, which includes 14 bytes that decoders ignore.
	/// </summary>
	private const int CoefficientsSize = 46;

	/// <summary>
	/// Builds a bank with one sound.
	/// </summary>
	/// <param name="audioType">The codec of the sound.</param>
	/// <param name="channels">The number of channels.</param>
	/// <param name="sampleCount">The number of samples in each channel.</param>
	/// <param name="data">The encoded sound.</param>
	public static byte[] Build(FmodAudioType audioType, int channels, int sampleCount, byte[] data)
	{
		using MemoryStream chunks = new();
		using BinaryWriter chunkWriter = new(chunks);
		ulong channelIndex = channels switch
		{
			2 => 1,
			6 => 2,
			8 => 3,
			_ => 0,
		};
		if (channels is not (1 or 2 or 6 or 8))
		{
			WriteChunkHeader(chunkWriter, ChannelsChunk, 1);
			chunkWriter.Write((byte)channels);
		}
		if (audioType is FmodAudioType.GCADPCM)
		{
			// With coefficients of 0, every sample is its nibble times the scale of the frame.
			WriteChunkHeader(chunkWriter, CoefficientsChunk, CoefficientsSize * channels);
			chunkWriter.Write(new byte[CoefficientsSize * channels]);
		}
		chunkWriter.Flush();

		using MemoryStream stream = new();
		using BinaryWriter writer = new(stream);
		writer.Write("FSB5"u8);
		writer.Write(1); // The version.
		writer.Write(1); // The number of sounds.
		writer.Write(sizeof(ulong) + (int)chunks.Length);
		writer.Write(0); // The size of the name table.
		writer.Write(data.Length);
		writer.Write((uint)audioType);
		// Flags, a hash and other values that are not needed to decode the sound.
		writer.Write(new byte[32]);
		writer.Write((chunks.Length > 0 ? 1UL : 0) | (FrequencyIndex << 1) | (channelIndex << 5) | ((ulong)sampleCount << 34));
		writer.Write(chunks.ToArray());
		writer.Write(data);
		writer.Flush();
		return stream.ToArray();
	}

	private static void WriteChunkHeader(BinaryWriter writer, uint type, int size)
	{
		writer.Write(((uint)size << 1) | (type << 25));
	}
}
