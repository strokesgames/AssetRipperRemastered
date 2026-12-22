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
