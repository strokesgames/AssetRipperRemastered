using Fmod5Sharp.FmodTypes;
using NAudio.Wave;

namespace AssetRipper.Export.Modules.Audio;

/// <summary>
/// Rebuilds FMOD samples as standard audio files.
/// </summary>
/// <remarks>
/// Fmod5Sharp returns the whole buffer of its stream for integer PCM samples, so a short clip comes out with extra bytes after its samples,
/// and it writes them as mono when there are more than two channels. Those samples are written here instead.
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
			data = RebuildPcm(sample.SampleBytes, sample.Metadata.Frequency, (int)sample.Metadata.Channels, sampleSize, (int)sample.Metadata.SampleCount);
			extension = WavExtension;
			return true;
		}
		return sample.RebuildAsStandardFileFormat(out data, out extension);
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
}
