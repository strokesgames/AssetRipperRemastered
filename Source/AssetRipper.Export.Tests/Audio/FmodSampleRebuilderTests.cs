using AssetRipper.Export.Modules.Audio;
using Fmod5Sharp.FmodTypes;
using System.Buffers.Binary;
using System.Text;

namespace AssetRipper.Export.Tests.Audio;

/// <summary>
/// Tests for <see cref="FmodSampleRebuilder"/>, which writes WAV files whose RIFF and data chunk sizes are set.
/// </summary>
internal class FmodSampleRebuilderTests
{
	private const int Frequency = 22050;
	private const int SampleCount = 10;

	/// <summary>
	/// The offset of the first chunk after the RIFF header.
	/// </summary>
	private const int FirstChunkOffset = 12;

	/// <summary>
	/// The size of a chunk header, which holds the chunk identifier and size.
	/// </summary>
	private const int ChunkHeaderSize = 8;

	/// <summary>
	/// The size of the format chunk made by <see cref="CreateFormatChunk"/>, including its header.
	/// </summary>
	private const int FormatChunkSize = ChunkHeaderSize + 16;

	[Test]
	[Arguments(FmodAudioType.PCM8, 1)]
	[Arguments(FmodAudioType.PCM16, 2)]
	[Arguments(FmodAudioType.PCM32, 4)]
	public async Task IntegerPcmFormatsAreRebuiltWithTheirSampleSize(FmodAudioType audioType, int expectedSampleSize)
	{
		bool isPcm = FmodSampleRebuilder.TryGetPcmSampleSize(audioType, out int sampleSize);

		using (Assert.Multiple())
		{
			await Assert.That(isPcm).IsTrue();
			await Assert.That(sampleSize).IsEqualTo(expectedSampleSize);
		}
	}

	[Test]
	[Arguments(FmodAudioType.PCM24)]
	[Arguments(FmodAudioType.PCMFLOAT)]
	[Arguments(FmodAudioType.GCADPCM)]
	[Arguments(FmodAudioType.IMAADPCM)]
	[Arguments(FmodAudioType.VORBIS)]
	public async Task OtherFormatsAreNotRebuiltAsIntegerPcm(FmodAudioType audioType)
	{
		bool isPcm = FmodSampleRebuilder.TryGetPcmSampleSize(audioType, out int sampleSize);

		using (Assert.Multiple())
		{
			await Assert.That(isPcm).IsFalse();
			await Assert.That(sampleSize).IsEqualTo(0);
		}
	}

	[Test]
	[Arguments(1, 1)]
	[Arguments(1, 2)]
	[Arguments(2, 1)]
	[Arguments(2, 2)]
	public async Task RebuiltPcmHeaderDescribesTheSamples(int sampleSize, int channels)
	{
		int dataSize = sampleSize * channels * SampleCount;
		byte[] samples = CreateSamples(dataSize);

		byte[] wav = FmodSampleRebuilder.RebuildPcm(samples, Frequency, channels, sampleSize, SampleCount);

		int format = FindChunk(wav, "fmt ");
		int data = FindChunk(wav, "data");
		using (Assert.Multiple())
		{
			await Assert.That(Encoding.ASCII.GetString(wav, 0, 4)).IsEqualTo("RIFF");
			await Assert.That(Encoding.ASCII.GetString(wav, 8, 4)).IsEqualTo("WAVE");
			await Assert.That(ReadInt32(wav, 4)).IsEqualTo(wav.Length - 8);
			await Assert.That(ReadUInt16(wav, format + 8)).IsEqualTo(1).Because("1 is the format tag of integer PCM");
			await Assert.That(ReadUInt16(wav, format + 10)).IsEqualTo(channels);
			await Assert.That(ReadInt32(wav, format + 12)).IsEqualTo(Frequency);
			await Assert.That(ReadInt32(wav, format + 16)).IsEqualTo(Frequency * channels * sampleSize);
			await Assert.That(ReadUInt16(wav, format + 20)).IsEqualTo(channels * sampleSize);
			await Assert.That(ReadUInt16(wav, format + 22)).IsEqualTo(sampleSize * 8);
			await Assert.That(ReadInt32(wav, data + 4)).IsEqualTo(dataSize);
			await Assert.That(wav.AsSpan(data + ChunkHeaderSize, dataSize).SequenceEqual(samples)).IsTrue();
		}
	}

	[Test]
	public async Task RebuiltPcmLeavesOutBytesAfterTheLastSample()
	{
		const int SampleSize = 2;
		const int Channels = 2;
		int dataSize = SampleSize * Channels * SampleCount;
		// FMOD sample data is padded, so the sample bytes can run past the last sample.
		byte[] samples = CreateSamples(dataSize + 24);

		byte[] wav = FmodSampleRebuilder.RebuildPcm(samples, Frequency, Channels, SampleSize, SampleCount);

		int data = FindChunk(wav, "data");
		using (Assert.Multiple())
		{
			await Assert.That(ReadInt32(wav, 4)).IsEqualTo(wav.Length - 8);
			await Assert.That(ReadInt32(wav, data + 4)).IsEqualTo(dataSize);
			await Assert.That(wav.Length).IsEqualTo(data + ChunkHeaderSize + dataSize);
			await Assert.That(wav.AsSpan(data + ChunkHeaderSize).SequenceEqual(samples.AsSpan(0, dataSize))).IsTrue();
		}
	}

	[Test]
	public async Task ZeroRiffAndDataSizesAreFilledFromTheFileLength()
	{
		byte[] wav = CreateWav(0, CreateFormatChunk(), new Chunk("data", 0, CreateSamples(6)));

		FmodSampleRebuilder.FillWavSizes(wav);

		const int DataOffset = FirstChunkOffset + FormatChunkSize;
		using (Assert.Multiple())
		{
			await Assert.That(Encoding.ASCII.GetString(wav, DataOffset, 4)).IsEqualTo("data");
			await Assert.That(ReadInt32(wav, 4)).IsEqualTo(wav.Length - 8);
			await Assert.That(ReadInt32(wav, DataOffset + 4)).IsEqualTo(6);
		}
	}

	[Test]
	public async Task DataSizeIsFilledWhenAnotherChunkPrecedesTheData()
	{
		// Non-PCM WAV files have a fact chunk between the format and the data.
		byte[] wav = CreateWav(0, CreateFormatChunk(), new Chunk("fact", 4, [10, 0, 0, 0]), new Chunk("data", 0, CreateSamples(8)));

		FmodSampleRebuilder.FillWavSizes(wav);

		const int FactOffset = FirstChunkOffset + FormatChunkSize;
		const int DataOffset = FactOffset + ChunkHeaderSize + 4;
		using (Assert.Multiple())
		{
			await Assert.That(Encoding.ASCII.GetString(wav, DataOffset, 4)).IsEqualTo("data");
			await Assert.That(ReadInt32(wav, 4)).IsEqualTo(wav.Length - 8);
			await Assert.That(ReadInt32(wav, DataOffset + 4)).IsEqualTo(8);
			await Assert.That(ReadInt32(wav, FactOffset + 4)).IsEqualTo(4).Because("the size of the fact chunk was already set");
		}
	}

	[Test]
	public async Task DataSizeIsFilledAfterAnOddSizedChunkAndItsPadding()
	{
		byte[] wav = CreateWav(0, CreateFormatChunk(), new Chunk("LIST", 3, [1, 2, 3]), new Chunk("data", 0, CreateSamples(4)));

		FmodSampleRebuilder.FillWavSizes(wav);

		// The three byte chunk is followed by a pad byte, so the data chunk starts four bytes after its header.
		const int DataOffset = FirstChunkOffset + FormatChunkSize + ChunkHeaderSize + 4;
		using (Assert.Multiple())
		{
			await Assert.That(Encoding.ASCII.GetString(wav, DataOffset, 4)).IsEqualTo("data");
			await Assert.That(ReadInt32(wav, 4)).IsEqualTo(wav.Length - 8);
			await Assert.That(ReadInt32(wav, DataOffset + 4)).IsEqualTo(4);
		}
	}

	[Test]
	public async Task SizesThatAreAlreadySetAreLeftAlone()
	{
		// The sizes differ from the ones the file length gives, so a recomputed size would show.
		byte[] wav = CreateWav(1000, CreateFormatChunk(), new Chunk("data", 2, CreateSamples(6)));
		byte[] original = [.. wav];

		FmodSampleRebuilder.FillWavSizes(wav);

		await Assert.That(wav.SequenceEqual(original)).IsTrue();
	}

	[Test]
	public async Task RebuiltPcmIsLeftUnchanged()
	{
		byte[] wav = FmodSampleRebuilder.RebuildPcm(CreateSamples(4 * SampleCount), Frequency, 2, 2, SampleCount);
		byte[] original = [.. wav];

		FmodSampleRebuilder.FillWavSizes(wav);

		await Assert.That(wav.SequenceEqual(original)).IsTrue();
	}

	[Test]
	public async Task ZeroedSizesOfAWavFileAreRestored()
	{
		byte[] expected = FmodSampleRebuilder.RebuildPcm(CreateSamples(4 * SampleCount), Frequency, 2, 2, SampleCount);
		byte[] wav = [.. expected];
		// This is the header Fmod5Sharp returns, because it takes the bytes before WaveFileWriter writes the sizes.
		BinaryPrimitives.WriteUInt32LittleEndian(wav.AsSpan(4), 0);
		BinaryPrimitives.WriteUInt32LittleEndian(wav.AsSpan(FindChunk(wav, "data") + 4), 0);

		FmodSampleRebuilder.FillWavSizes(wav);

		await Assert.That(wav.SequenceEqual(expected)).IsTrue();
	}

	[Test]
	[Arguments("")]
	// "RIFF", a size of 0 and "WAV": too short to hold a RIFF header.
	[Arguments("5249464600000000574156")]
	// "OggS" followed by zeros.
	[Arguments("4F676753000000000000000000000000")]
	// "RIFF", a size of 0, "AVI " and an empty "LIST" chunk: a RIFF file that is not a WAVE file.
	[Arguments("5249464600000000415649204C49535400000000")]
	public async Task InputThatIsNotAWavFileIsLeftUnchanged(string hex)
	{
		byte[] data = Convert.FromHexString(hex);
		byte[] original = [.. data];

		FmodSampleRebuilder.FillWavSizes(data);

		await Assert.That(data.SequenceEqual(original)).IsTrue();
	}

	[Test]
	public async Task AChunkThatRunsPastTheEndOfTheFileEndsTheSearch()
	{
		byte[] wav = CreateWav(0, new Chunk("fmt ", 0xFFFFFF00, CreatePcmFormat()), new Chunk("data", 0, CreateSamples(6)));
		byte[] original = [.. wav];

		FmodSampleRebuilder.FillWavSizes(wav);

		using (Assert.Multiple())
		{
			await Assert.That(ReadInt32(wav, 4)).IsEqualTo(wav.Length - 8);
			await Assert.That(wav.AsSpan(8).SequenceEqual(original.AsSpan(8))).IsTrue().Because("the data chunk after the oversized chunk is not reached");
		}
	}

	/// <summary>
	/// A RIFF chunk whose declared size can differ from the length of its content.
	/// </summary>
	private readonly record struct Chunk(string Id, uint Size, byte[] Content);

	/// <summary>
	/// Builds a RIFF WAVE file from chunks, keeping the declared sizes as given.
	/// </summary>
	private static byte[] CreateWav(uint riffSize, params Chunk[] chunks)
	{
		using MemoryStream stream = new();
		using BinaryWriter writer = new(stream);
		writer.Write("RIFF"u8);
		writer.Write(riffSize);
		writer.Write("WAVE"u8);
		foreach (Chunk chunk in chunks)
		{
			writer.Write(Encoding.ASCII.GetBytes(chunk.Id));
			writer.Write(chunk.Size);
			writer.Write(chunk.Content);
			if (chunk.Content.Length % 2 != 0)
			{
				// Chunks are padded to an even size.
				writer.Write((byte)0);
			}
		}
		writer.Flush();
		return stream.ToArray();
	}

	private static Chunk CreateFormatChunk()
	{
		return new Chunk("fmt ", 16, CreatePcmFormat());
	}

	/// <summary>
	/// Creates the content of a format chunk for 16 bit mono PCM at 22050 Hz.
	/// </summary>
	private static byte[] CreatePcmFormat()
	{
		return Convert.FromHexString("0100" + "0100" + "22560000" + "44AC0000" + "0200" + "1000");
	}

	/// <summary>
	/// Creates sample bytes that differ from their neighbors, so that a shifted or truncated copy does not match.
	/// </summary>
	private static byte[] CreateSamples(int length)
	{
		byte[] samples = new byte[length];
		for (int i = 0; i < samples.Length; i++)
		{
			samples[i] = (byte)((i * 7 + 3) % 251);
		}
		return samples;
	}

	/// <summary>
	/// Finds the offset of a chunk in a well-formed WAV file.
	/// </summary>
	private static int FindChunk(byte[] wav, string id)
	{
		int offset = FirstChunkOffset;
		while (offset + ChunkHeaderSize <= wav.Length)
		{
			if (Encoding.ASCII.GetString(wav, offset, 4) == id)
			{
				return offset;
			}
			int size = ReadInt32(wav, offset + 4);
			offset += ChunkHeaderSize + size + (size & 1);
		}
		throw new InvalidDataException($"The file has no '{id}' chunk.");
	}

	private static int ReadInt32(byte[] data, int offset)
	{
		return BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(offset));
	}

	private static int ReadUInt16(byte[] data, int offset)
	{
		return BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(offset));
	}
}
