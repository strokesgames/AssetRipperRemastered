using AssetRipper.Assets.Collections;
using AssetRipper.Export.Modules.Audio;
using AssetRipper.IO.Files.ResourceFiles;
using AssetRipper.Primitives;
using AssetRipper.SourceGenerated.Classes.ClassID_83;
using AssetRipper.SourceGenerated.Extensions;
using Fmod5Sharp.FmodTypes;
using NAudio.Wave;
using System.Buffers.Binary;
using System.Text;

namespace AssetRipper.Export.Tests.Audio;

/// <summary>
/// Tests for <see cref="AudioClipDecoder"/> with small sound banks of each codec.
/// </summary>
internal class AudioClipDecoderTests
{
	/// <summary>
	/// The number of samples in one channel of an IMA ADPCM block.
	/// </summary>
	private const int ImaBlockSamples = 64;

	/// <summary>
	/// The highest step index of IMA ADPCM. With it, a nibble of 7 adds 61436 and a nibble of 15 subtracts 61436.
	/// </summary>
	private const byte LargestImaStep = 88;

	/// <summary>
	/// The size of the header that <see cref="WaveFileWriter"/> writes before integer PCM samples.
	/// </summary>
	private const int WavHeaderSize = 44;

	/// <summary>
	/// The number of samples in an FADPCM block.
	/// </summary>
	private const int FadpcmBlockSamples = 256;

	[Test]
	[Arguments(32000, 0x77, short.MaxValue)]
	[Arguments(-32000, 0xFF, short.MinValue)]
	public async Task LoudImaAdpcmStaysAtTheLimitOfTheSampleRange(int firstSample, int nibbles, int limit)
	{
		byte[] block = CreateImaBlock(1, [(short)firstSample], (byte)nibbles);

		short[] samples = ReadSamples(Decode(FmodAudioType.IMAADPCM, 1, ImaBlockSamples, block, "wav"));

		// The first sample is stored in the header of the block, and every later one is past the limit.
		int[] expected = [firstSample, .. Enumerable.Repeat(limit, ImaBlockSamples - 1)];
		await Assert.That(samples.Select(sample => (int)sample).SequenceEqual(expected)).IsTrue().Because(string.Join(' ', samples));
	}

	[Test]
	public async Task ImaAdpcmContinuesFromTheLimit()
	{
		// The low nibble comes first, so the samples go up and down in turn.
		byte[] block = CreateImaBlock(1, [32000], 0xF7);

		short[] samples = ReadSamples(Decode(FmodAudioType.IMAADPCM, 1, ImaBlockSamples, block, "wav"));

		await Assert.That(samples[0]).IsEqualTo((short)32000);
		for (int i = 1; i < samples.Length; i++)
		{
			int expected = i % 2 != 0 ? short.MaxValue : short.MaxValue - 61436;
			await Assert.That((int)samples[i]).IsEqualTo(expected).Because($"this is sample {i}");
		}
	}

	[Test]
	public async Task LoudStereoImaAdpcmKeepsItsChannelsApart()
	{
		byte[] block = CreateImaBlock(2, [32000, -32000], 0x77, 0xFF);

		short[] samples = ReadSamples(Decode(FmodAudioType.IMAADPCM, 2, ImaBlockSamples, block, "wav"));

		short[] left = samples.Where((_, i) => i % 2 == 0).ToArray();
		short[] right = samples.Where((_, i) => i % 2 != 0).ToArray();
		using (Assert.Multiple())
		{
			await Assert.That(left.Length).IsEqualTo(ImaBlockSamples);
			await Assert.That(right.Length).IsEqualTo(ImaBlockSamples);
			await Assert.That(left.Skip(1).All(sample => sample == short.MaxValue)).IsTrue().Because(string.Join(' ', left));
			await Assert.That(right.Skip(1).All(sample => sample == short.MinValue)).IsTrue().Because(string.Join(' ', right));
		}
	}

	[Test]
	[Arguments(FmodAudioType.PCM8, 1, 40, 40, 1)]
	[Arguments(FmodAudioType.PCM16, 1, 40, 80, 2)]
	[Arguments(FmodAudioType.PCM16, 2, 40, 160, 2)]
	[Arguments(FmodAudioType.PCM16, 4, 40, 320, 2)]
	[Arguments(FmodAudioType.PCM16, 6, 40, 480, 2)]
	[Arguments(FmodAudioType.PCM32, 2, 40, 320, 4)]
	[Arguments(FmodAudioType.IMAADPCM, 1, ImaBlockSamples, 36, 2)]
	[Arguments(FmodAudioType.IMAADPCM, 2, ImaBlockSamples, 72, 2)]
	[Arguments(FmodAudioType.GCADPCM, 1, 28, 16, 2)]
	[Arguments(FmodAudioType.FADPCM, 1, FadpcmBlockSamples, 140, 2)]
	[Arguments(FmodAudioType.FADPCM, 2, FadpcmBlockSamples, 280, 2)]
	public async Task WavHeaderDescribesTheSamples(FmodAudioType audioType, int channels, int sampleCount, int encodedSize, int sampleSize)
	{
		byte[] wav = Decode(audioType, channels, sampleCount, new byte[encodedSize], "wav");

		int dataSize = sampleCount * channels * sampleSize;
		using WaveFileReader reader = new(new MemoryStream(wav));
		using (Assert.Multiple())
		{
			await Assert.That(Encoding.ASCII.GetString(wav, 0, 4)).IsEqualTo("RIFF");
			await Assert.That(BinaryPrimitives.ReadInt32LittleEndian(wav.AsSpan(4))).IsEqualTo(wav.Length - 8);
			await Assert.That(reader.WaveFormat.Encoding).IsEqualTo(WaveFormatEncoding.Pcm);
			await Assert.That(reader.WaveFormat.SampleRate).IsEqualTo(FsbBuilder.Frequency);
			await Assert.That(reader.WaveFormat.Channels).IsEqualTo(channels);
			await Assert.That(reader.WaveFormat.BitsPerSample).IsEqualTo(sampleSize * 8);
			await Assert.That(reader.WaveFormat.BlockAlign).IsEqualTo(channels * sampleSize);
			await Assert.That(reader.Length).IsEqualTo(dataSize);
			await Assert.That((long)wav.Length).IsEqualTo(reader.Length + WavHeaderSize).Because("nothing follows the samples");
		}
	}

	[Test]
	public async Task MpegFramesAreExportedWithoutTheirPadding()
	{
		// Layer 3 frames with 128 kbit/s at 44100 Hz. Bit 9 of the header makes the second one a byte longer.
		byte[] first = CreateMpegFrame(0xFFFB9000, 417, 0x11);
		byte[] second = CreateMpegFrame(0xFFFB9200, 418, 0x22);
		// Sound banks pad each frame to a multiple of 4 bytes.
		byte[] data = [.. first, 0, 0, 0, .. second, 0, 0];

		byte[] mp3 = Decode(FmodAudioType.MPEG, 2, 2 * 1152, data, "mp3");

		byte[] expected = [.. first, .. second];
		await Assert.That(mp3.SequenceEqual(expected)).IsTrue();
	}

	[Test]
	[Arguments(FmodAudioType.XMA, 2)]
	[Arguments(FmodAudioType.MPEG, 6)]
	public async Task ClipsThatCannotBeDecodedAreReported(FmodAudioType audioType, int channels)
	{
		IAudioClip clip = CreateClip(FsbBuilder.Build(audioType, channels, 1152, CreateMpegFrame(0xFFFB9000, 417, 0x11)));

		bool decoded = AudioClipDecoder.TryDecode(clip, out byte[]? data, out string? extension, out string? message);

		using (Assert.Multiple())
		{
			await Assert.That(decoded).IsFalse();
			await Assert.That(data).IsNull();
			await Assert.That(extension).IsNull();
			await Assert.That(message).Contains(audioType.ToString());
		}
	}

	private static byte[] Decode(FmodAudioType audioType, int channels, int sampleCount, byte[] data, string expectedExtension)
	{
		IAudioClip clip = CreateClip(FsbBuilder.Build(audioType, channels, sampleCount, data));
		if (!AudioClipDecoder.TryDecode(clip, out byte[]? decoded, out string? extension, out string? message))
		{
			throw new InvalidDataException(message);
		}
		if (extension != expectedExtension)
		{
			throw new InvalidDataException($"The clip was decoded as '{extension}' instead of '{expectedExtension}'.");
		}
		return decoded;
	}

	/// <summary>
	/// Creates a clip whose data is in a resource file, as in a build.
	/// </summary>
	private static IAudioClip CreateClip(byte[] bank)
	{
		const string ResourceName = "sharedassets0.resource";
		ProcessedAssetCollection collection = AssetCreator.CreateCollection(UnityVersion.V_2022);
		collection.Bundle.AddResource(new ResourceFile(bank, ResourceName, ResourceName));
		IAudioClip clip = collection.CreateAudioClip();
		clip.Name = "Sound";
		clip.Resource!.Source = ResourceName;
		clip.Resource.Offset = 0;
		clip.Resource.Size = (ulong)bank.Length;
		return clip;
	}

	/// <summary>
	/// Creates an IMA ADPCM block with the largest step.
	/// </summary>
	/// <param name="channels">The number of channels.</param>
	/// <param name="firstSamples">The first sample of each channel, which the block stores without compression.</param>
	/// <param name="nibbles">The byte that holds two nibbles, repeated for the whole channel.</param>
	private static byte[] CreateImaBlock(int channels, short[] firstSamples, params byte[] nibbles)
	{
		byte[] block = new byte[36 * channels];
		for (int channel = 0; channel < channels; channel++)
		{
			BinaryPrimitives.WriteInt16LittleEndian(block.AsSpan(4 * channel), firstSamples[channel]);
			block[4 * channel + 2] = LargestImaStep;
		}
		for (int i = 4 * channels; i < block.Length; i++)
		{
			// The channels take turns of 4 bytes.
			block[i] = nibbles[i / 4 % channels];
		}
		return block;
	}

	private static byte[] CreateMpegFrame(uint header, int size, byte content)
	{
		byte[] frame = new byte[size];
		Array.Fill(frame, content);
		BinaryPrimitives.WriteUInt32BigEndian(frame, header);
		return frame;
	}

	/// <summary>
	/// Reads the samples of a 16 bit WAV file.
	/// </summary>
	private static short[] ReadSamples(byte[] wav)
	{
		short[] samples = new short[(wav.Length - WavHeaderSize) / sizeof(short)];
		for (int i = 0; i < samples.Length; i++)
		{
			samples[i] = BinaryPrimitives.ReadInt16LittleEndian(wav.AsSpan(WavHeaderSize + i * sizeof(short)));
		}
		return samples;
	}
}
