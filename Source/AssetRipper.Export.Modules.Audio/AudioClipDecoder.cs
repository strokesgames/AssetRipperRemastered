using AssetRipper.SourceGenerated.Classes.ClassID_83;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.NativeEnums.Fmod;
using Fmod5Sharp;
using Fmod5Sharp.FmodTypes;
using Fmod5Sharp.Util;
using NAudio.Wave;
using System.Buffers.Binary;

namespace AssetRipper.Export.Modules.Audio;

public static class AudioClipDecoder
{
	public static bool TryDecode(
		IAudioClip audioClip,
		[NotNullWhen(true)] out byte[]? decodedData,
		[NotNullWhen(true)] out string? fileExtension,
		[NotNullWhen(false)] out string? message)
	{
		byte[] rawData = audioClip.GetAudioData();

		if (rawData.Length == 0)
		{
			decodedData = null;
			fileExtension = null;
			message = $"Can't decode audio clip '{audioClip.Name}' with default decoder because its audio data could not be found.";
			return false;
		}

		if (audioClip.Has_Type())
		{
			fileExtension = audioClip.GetSoundType().ToRawExtension();
			decodedData = rawData;
			message = null;
			return true;
		}
		else if (CheckMagic(rawData, "FSB5"u8))
		{
			FmodAudioType audioType = (FmodAudioType)uint.MaxValue;
			try
			{
				if (FsbLoader.TryLoadFsbFromByteArray(rawData, out FmodSoundBank? fsbData))
				{
					audioType = fsbData!.Header.AudioType;
					if (audioType.IsSupported() && TryRebuild(fsbData.Samples.Single(), audioType, out decodedData, out fileExtension))
					{
						message = null;
						return true;
					}
					else
					{
						decodedData = null;
						fileExtension = null;
						message = $"Can't decode audio clip '{audioClip.Name}' with Fmod5Sharp because it's '{audioType}' encoded.";
						return false;
					}
				}
			}
			catch (Exception ex)
			{
				decodedData = null;
				fileExtension = null;
				message = $"Failed to convert audio ({audioType})\n{ex}";
				return false;
			}
		}
		else if (CheckMagic(rawData, "IMPM"u8))
		{
			fileExtension = FmodSoundType.It.ToRawExtension();
			decodedData = rawData;
			message = null;
			return true;
		}
		else if (CheckMagic(rawData, "Extended Module: "u8))
		{
			fileExtension = FmodSoundType.Xm.ToRawExtension();
			decodedData = rawData;
			message = null;
			return true;
		}
		// https://moddingwiki.shikadi.net/wiki/S3M_Format
		else if (CheckMagic(rawData, "SCRM"u8, 156))
		{
			fileExtension = FmodSoundType.S3m.ToRawExtension();
			decodedData = rawData;
			message = null;
			return true;
		}
		// https://www.aes.id.au/modformat.html
		else if (
			CheckMagic(rawData, "M.K."u8, 1080) ||
			CheckMagic(rawData, "M!K!"u8, 1080) ||
			CheckMagic(rawData, "FLT4"u8, 1080) ||
			CheckMagic(rawData, "FLT8"u8, 1080) ||
			CheckMagic(rawData, "4CHN"u8, 1080) ||
			CheckMagic(rawData, "6CHN"u8, 1080) ||
			CheckMagic(rawData, "8CHN"u8, 1080))
		{
			fileExtension = FmodSoundType.Mod.ToRawExtension();
			decodedData = rawData;
			message = null;
			return true;
		}

		decodedData = null;
		fileExtension = null;
		Span<char> asciiCharacters = stackalloc char[4];
		CopyPrintable(rawData, asciiCharacters);
		Span<char> hexCharacters = stackalloc char[8];
		CopyHex(rawData, hexCharacters);
		message = $"Failed to convert audio starting with '{asciiCharacters}' ({hexCharacters})";
		return false;
	}

	/// <summary>
	/// Fmod5Sharp reads the bytes of PCM, GCADPCM and IMAADPCM samples before NAudio's WaveFileWriter writes the WAV header sizes,
	/// so those files come out with RIFF and data chunk sizes of 0, which Unity cannot read. PCM samples are written here instead,
	/// and the sizes of the other WAV files are filled in.
	/// </summary>
	private static bool TryRebuild(FmodSample sample, FmodAudioType audioType, [NotNullWhen(true)] out byte[]? data, [NotNullWhen(true)] out string? extension)
	{
		if (audioType is FmodAudioType.PCM8 or FmodAudioType.PCM16 or FmodAudioType.PCM32)
		{
			data = RebuildPcm(sample, audioType);
			extension = "wav";
			return true;
		}
		if (!sample.RebuildAsStandardFileFormat(out data, out extension) || data is null || extension is null)
		{
			data = null;
			extension = null;
			return false;
		}
		if (extension == "wav")
		{
			FillWavSizes(data);
		}
		return true;
	}

	private static byte[] RebuildPcm(FmodSample sample, FmodAudioType audioType)
	{
		int width = audioType switch
		{
			FmodAudioType.PCM8 => 1,
			FmodAudioType.PCM16 => 2,
			_ => 4,
		};
		int channels = sample.Metadata.IsStereo ? 2 : 1;
		WaveFormat format = WaveFormat.CreateCustomFormat(
			WaveFormatEncoding.Pcm,
			sample.Metadata.Frequency,
			channels,
			sample.Metadata.Frequency * channels * width,
			channels * width,
			width * 8);
		using MemoryStream stream = new();
		using WaveFileWriter writer = new(stream, format);
		writer.Write(sample.SampleBytes, 0, channels * width * (int)sample.Metadata.SampleCount);
		writer.Flush();
		return stream.ToArray();
	}

	/// <summary>
	/// Fills in RIFF and data chunk sizes that were left at 0, from the length of the file.
	/// </summary>
	private static void FillWavSizes(byte[] data)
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

	private static bool CheckMagic(byte[] data, ReadOnlySpan<byte> magic, int startIndex = 0)
	{
		if (data.Length < magic.Length + startIndex)
		{
			return false;
		}
		return data.AsSpan(startIndex, magic.Length).SequenceEqual(magic);
	}

	private static void CopyPrintable(ReadOnlySpan<byte> data, Span<char> characters)
	{
		const char FillCharacter = 'Ø';
		characters.Fill(FillCharacter);
		for (int i = 0; i < data.Length && i < characters.Length; i++)
		{
			char c = (char)data[i];
			if (IsAsciiPrintable(c) && c != '\t')
			{
				characters[i] = c;
			}
		}

		static bool IsAsciiPrintable(char c) => c >= (char)32 && c <= (char)126;
	}

	private static void CopyHex(ReadOnlySpan<byte> data, Span<char> characters)
	{
		ReadOnlySpan<char> hexCharacterLookup = ['0', '1', '2', '3', '4', '5', '6', '7', '8', '9', 'A', 'B', 'C', 'D', 'E', 'F'];
		const char FillCharacter = '0';
		characters.Fill(FillCharacter);
		for (int i = 0; i < data.Length && i < characters.Length / 2; i++)
		{
			byte b = data[i];
			int upper = (b & 0xF0) >> 4;
			characters[2 * i] = hexCharacterLookup[upper];
			int lower = b & 0x0F;
			characters[2 * i + 1] = hexCharacterLookup[lower];
		}
	}
}
