namespace AssetRipper.ShaderDecompiler.Blobs;

/// <summary>
/// One entry of the table at the start of a decompressed shader blob.
/// </summary>
/// <param name="Offset">The byte offset of the entry inside its segment.</param>
/// <param name="Length">The length of the entry in bytes.</param>
/// <param name="Segment">The index of the segment that holds the entry. Always 0 before Unity 2019.3.</param>
internal readonly record struct ShaderBlobEntry(int Offset, int Length, int Segment)
{
	/// <summary>
	/// Entries carry a segment index from Unity 2019.3 on.
	/// </summary>
	public static bool HasSegment(UnityVersion version)
	{
		return version.GreaterThanOrEquals(2019, 3);
	}

	/// <summary>
	/// Reads one entry.
	/// </summary>
	public static ShaderBlobEntry Read(ShaderBlobReader reader, UnityVersion version)
	{
		int offset = reader.ReadInt32();
		int length = reader.ReadInt32();
		int segment = HasSegment(version) ? reader.ReadInt32() : 0;
		return new ShaderBlobEntry(offset, length, segment);
	}
}
