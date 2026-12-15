using AssetRipper.Assets.Generics;
using AssetRipper.SourceGenerated.Classes.ClassID_48;
using K4os.Compression.LZ4;

namespace AssetRipper.ShaderDecompiler.Blobs;

/// <summary>
/// The decompressed blob of one graphics API of a shader: its segments and entry table.
/// </summary>
/// <remarks>
/// A shader stores one compressed blob per entry of its <c>platforms</c> list.
/// From Unity 2019.3 each blob is split into segments, and the entry table in segment 0 says which segment holds each entry.
/// Only the requested platform is decompressed.
/// </remarks>
internal sealed class ShaderPlatformBlob
{
	private readonly byte[][] segmentData;
	private readonly UnityVersion unityVersion;
	private readonly Dictionary<uint, ShaderSubProgramData> subPrograms = [];
	private readonly Dictionary<uint, ShaderParameters> parameterEntries = [];
	private readonly Lock cacheLock = new();

	/// <summary>
	/// Creates a platform blob from its decompressed segments.
	/// </summary>
	public ShaderPlatformBlob(byte[][] segments, UnityVersion version)
	{
		if (segments.Length == 0)
		{
			throw new ShaderBlobException("A shader blob needs at least one segment.");
		}
		segmentData = segments;
		unityVersion = version;

		ShaderBlobReader reader = new(segments[0]);
		int count = reader.ReadCount(2 * sizeof(int));
		ShaderBlobEntry[] entries = new ShaderBlobEntry[count];
		for (int i = 0; i < count; i++)
		{
			entries[i] = ShaderBlobEntry.Read(reader, version);
		}
		Entries = entries;
	}

	/// <summary>
	/// The entry table.
	/// </summary>
	public IReadOnlyList<ShaderBlobEntry> Entries { get; }

	/// <summary>
	/// Reads and caches the sub-program stored at <paramref name="blobIndex"/>.
	/// </summary>
	public ShaderSubProgramData GetSubProgram(uint blobIndex)
	{
		lock (cacheLock)
		{
			if (subPrograms.TryGetValue(blobIndex, out ShaderSubProgramData? cached))
			{
				return cached;
			}
		}

		ShaderBlobReader reader = CreateEntryReader(blobIndex);
		ShaderSubProgramData result = ShaderSubProgramData.Read(reader, unityVersion);
		lock (cacheLock)
		{
			subPrograms.TryAdd(blobIndex, result);
		}
		return result;
	}

	/// <summary>
	/// Reads and caches the separate parameter entry stored at <paramref name="blobIndex"/> (Unity 2021.2 and later).
	/// </summary>
	public ShaderParameters GetParameterEntry(uint blobIndex)
	{
		lock (cacheLock)
		{
			if (parameterEntries.TryGetValue(blobIndex, out ShaderParameters? cached))
			{
				return cached;
			}
		}

		ShaderBlobReader reader = CreateEntryReader(blobIndex);
		ShaderParameters result = ShaderParameterReader.ReadParameterEntry(reader, unityVersion);
		if (reader.Remaining != 0)
		{
			throw new ShaderBlobException($"Parameter entry {blobIndex} has {reader.Remaining} unread bytes.");
		}
		lock (cacheLock)
		{
			parameterEntries.TryAdd(blobIndex, result);
		}
		return result;
	}

	private ShaderBlobReader CreateEntryReader(uint blobIndex)
	{
		if (blobIndex >= (uint)Entries.Count)
		{
			throw new ShaderBlobException($"Blob index {blobIndex} is outside the entry table of {Entries.Count} entries.");
		}
		ShaderBlobEntry entry = Entries[(int)blobIndex];
		if (entry.Segment < 0 || entry.Segment >= segmentData.Length)
		{
			throw new ShaderBlobException($"Blob entry {blobIndex} points to segment {entry.Segment}, but the blob has {segmentData.Length}.");
		}
		return new ShaderBlobReader(segmentData[entry.Segment], entry.Offset, entry.Length);
	}

	/// <summary>
	/// Decompresses the blob of the platform at <paramref name="platformIndex"/> in the shader's <c>platforms</c> list.
	/// </summary>
	/// <exception cref="ShaderBlobException">The shader has no blob for that index, or decompression fails.</exception>
	public static ShaderPlatformBlob Decompress(IShader shader, int platformIndex)
	{
		UnityVersion version = shader.Collection.Version;
		byte[] compressed = shader.CompressedBlob ?? [];
		if (shader.Has_CompressedLengths_AssetList_AssetList_UInt32())
		{
			AssetList<AssetList<uint>> offsets = shader.Offsets_AssetList_AssetList_UInt32;
			AssetList<AssetList<uint>> compressedLengths = shader.CompressedLengths_AssetList_AssetList_UInt32;
			AssetList<AssetList<uint>> decompressedLengths = shader.DecompressedLengths_AssetList_AssetList_UInt32;
			CheckPlatformIndex(platformIndex, offsets.Count, compressedLengths.Count, decompressedLengths.Count);
			AssetList<uint> segmentOffsets = offsets[platformIndex];
			AssetList<uint> segmentCompressed = compressedLengths[platformIndex];
			AssetList<uint> segmentDecompressed = decompressedLengths[platformIndex];
			if (segmentOffsets.Count != segmentCompressed.Count || segmentOffsets.Count != segmentDecompressed.Count)
			{
				throw new ShaderBlobException($"The segment tables of platform {platformIndex} have different lengths.");
			}
			byte[][] segments = new byte[segmentOffsets.Count][];
			for (int i = 0; i < segments.Length; i++)
			{
				segments[i] = DecompressSegment(compressed, segmentOffsets[i], segmentCompressed[i], segmentDecompressed[i]);
			}
			return new ShaderPlatformBlob(segments, version);
		}
		else if (shader.Has_CompressedLengths_AssetList_UInt32())
		{
			AssetList<uint> offsets = shader.Offsets_AssetList_UInt32;
			AssetList<uint> compressedLengths = shader.CompressedLengths_AssetList_UInt32;
			AssetList<uint> decompressedLengths = shader.DecompressedLengths_AssetList_UInt32;
			CheckPlatformIndex(platformIndex, offsets.Count, compressedLengths.Count, decompressedLengths.Count);
			byte[] segment = DecompressSegment(compressed, offsets[platformIndex], compressedLengths[platformIndex], decompressedLengths[platformIndex]);
			return new ShaderPlatformBlob([segment], version);
		}
		else if (shader.Has_CompressedBlob() && compressed.Length > 0 && platformIndex == 0)
		{
			byte[] segment = DecompressSegment(compressed, 0, (uint)compressed.Length, shader.DecompressedSize);
			return new ShaderPlatformBlob([segment], version);
		}
		else
		{
			throw new ShaderBlobException($"The shader has no compressed blob for platform index {platformIndex}.");
		}
	}

	/// <summary>
	/// Decompresses one LZ4 segment and checks its length.
	/// </summary>
	public static byte[] DecompressSegment(byte[] compressed, uint offset, uint compressedLength, uint decompressedLength)
	{
		if ((ulong)offset + compressedLength > (ulong)compressed.Length)
		{
			throw new ShaderBlobException($"Segment {offset}+{compressedLength} is outside the {compressed.Length} byte compressed blob.");
		}
		if (decompressedLength > int.MaxValue)
		{
			throw new ShaderBlobException($"Segment size {decompressedLength} is too large.");
		}
		byte[] result = new byte[decompressedLength];
		int written = LZ4Codec.Decode(compressed, (int)offset, (int)compressedLength, result, 0, result.Length);
		if (written != result.Length)
		{
			throw new ShaderBlobException($"Decompressed {written} bytes, expected {decompressedLength}.");
		}
		return result;
	}

	private static void CheckPlatformIndex(int platformIndex, int offsetCount, int compressedCount, int decompressedCount)
	{
		if (platformIndex < 0 || platformIndex >= offsetCount || platformIndex >= compressedCount || platformIndex >= decompressedCount)
		{
			throw new ShaderBlobException($"Platform index {platformIndex} is outside the shader's blob tables ({offsetCount} entries).");
		}
	}
}
