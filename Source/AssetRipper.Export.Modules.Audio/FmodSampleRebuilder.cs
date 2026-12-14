using Fmod5Sharp.FmodTypes;
using NAudio.Wave;
using System.Buffers.Binary;

namespace AssetRipper.Export.Modules.Audio;

/// <summary>
/// Rebuilds FMOD samples as standard audio files whose WAV headers Unity can read.
/// </summary>
/// <remarks>
/// Fmod5Sharp reads the bytes of PCM, GCADPCM and IMAADPCM samples before NAudio's WaveFileWriter writes the WAV header sizes,
/// so those files come out with RIFF and data chunk sizes of 0, which Unity cannot read. PCM samples are written here instead,
/// and the sizes of the other WAV files are filled in.
/// </remarks>
public static class FmodSampleRebuilder
{
	private const string WavExtension = "wav";

	/// <summary>
	/// Rebuilds a sample as a standard audio file.
	/// </summary>
	/// <param name="sample">The sample to rebuild.</param>
	/// <param name="audioType">The audio type of the sound bank that holds the sample.</param>
	/// <param name="data">The rebuilt file.</param>
	/// <param name="extension">The extension of the rebuilt file, without a leading period.</param>
	/// <returns><see langword="true"/> if the sample was rebuilt.</returns>
	internal static bool TryRebuild(FmodSample sample, FmodAudioType audioType, [NotNullWhen(true)] out byte[]? data, [NotNullWhen(true)] out string? extension)
	{
		if (TryGetPcmSampleSize(audioType, out int sampleSize))
		{
			int channels = sample.Metadata.IsStereo ? 2 : 1;
			data = RebuildPcm(sample.SampleBytes, sample.Metadata.Frequency, channels, sampleSize, (int)sample.Metadata.SampleCount);
			extension = WavExtension;
			return true;
		}
		if (!sample.RebuildAsStandardFileFormat(out data, out extension) || data is null || extension is null)
		{
			data = null;
			extension = null;
			return false;
		}
		if (extension == WavExtension)
		{
			FillWavSizes(data);
		}
		return true;
	}

	/// <summary>
	/// Gets the size of one sample of one channel for the integer PCM formats that <see cref="RebuildPcm"/> writes.
	/// </summary>
	/// <param name="audioType">The audio type of a sound bank.</param>
	/// <param name="sampleSize">The size in bytes of one sample of one channel, or 0 for any other audio type.</param>
	/// <returns><see langword="true"/> if the audio type is 8, 16 or 32 bit integer PCM.</returns>
	public static bool TryGetPcmSampleSize(FmodAudioType audioType, out int sampleSize)
	{
		sampleSize = audioType switch
		{
			FmodAudioType.PCM8 => 1,
			FmodAudioType.PCM16 => 2,
			FmodAudioType.PCM32 => 4,
			_ => 0,
		};
		return sampleSize != 0;
	}

	/// <summary>
	/// Writes interleaved integer PCM samples as a WAV file.
	/// </summary>
	/// <param name="samples">The interleaved samples. Bytes after the last sample, such as padding, are left out.</param>
	/// <param name="frequency">The sample rate in hertz.</param>
	/// <param name="channels">The number of channels.</param>
	/// <param name="sampleSize">The size in bytes of one sample of one channel.</param>
	/// <param name="sampleCount">The number of samples in each channel.</param>
	/// <returns>A WAV file with its RIFF and data chunk sizes set.</returns>
	public static byte[] RebuildPcm(byte[] samples, int frequency, int channels, int sampleSize, int sampleCount)
	{
		int blockAlign = channels * sampleSize;
		WaveFormat format = WaveFormat.CreateCustomFormat(
			WaveFormatEncoding.Pcm,
			frequency,
			channels,
			frequency * blockAlign,
			blockAlign,
			sampleSize * 8);
		using MemoryStream stream = new();
		using WaveFileWriter writer = new(stream, format);
		writer.Write(samples, 0, blockAlign * sampleCount);
		// Flushing the writer is what writes the RIFF and data chunk sizes into the header.
		writer.Flush();
		return stream.ToArray();
	}

	/// <summary>
	/// Fills in RIFF and data chunk sizes that were left at 0, from the length of the file.
	/// </summary>
	/// <remarks>
	/// Sizes that are already set are kept, and input that is not a RIFF WAVE file is left unchanged.
	/// </remarks>
	/// <param name="data">The WAV file, which is changed in place.</param>
	public static void FillWavSizes(byte[] data)
	{
		if (data.Length < 12 || !CheckMagic(data, "RIFF"u8) || !CheckMagic(data, "WAVE"u8, 8))
		{
			return;
		}
		if (BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(4)) == 0)
		{
			BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(4), (uint)(data.Length - 8));
		}
		int offset = 12;
		while (offset + 8 <= data.Length)
		{
			uint size = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(offset + 4));
			if (CheckMagic(data, "data"u8, offset))
			{
				if (size == 0)
				{
					BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(offset + 4), (uint)(data.Length - offset - 8));
				}
				return;
			}
			// Chunks are padded to an even size.
			long next = offset + 8L + size + (size & 1);
			if (next > data.Length)
			{
				return;
			}
			offset = (int)next;
		}
	}

	/// <summary>
	/// Whether the bytes at <paramref name="startIndex"/> match <paramref name="magic"/>.
	/// </summary>
	private static bool CheckMagic(byte[] data, ReadOnlySpan<byte> magic, int startIndex = 0)
	{
		if (data.Length < magic.Length + startIndex)
		{
			return false;
		}
		return data.AsSpan(startIndex, magic.Length).SequenceEqual(magic);
	}
}
