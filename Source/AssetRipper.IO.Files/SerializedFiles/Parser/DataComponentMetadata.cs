using AssetRipper.IO.Files.SerializedFiles.IO;

namespace AssetRipper.IO.Files.SerializedFiles.Parser;

/// <summary>
/// The part of a Unity 7 serialized file's metadata between the shared subtree table and the UserInformation string.
/// </summary>
/// <remarks>
/// <para>
/// Generation 28 and later write 8 bytes there, which are zero in every examined file. They are most likely the entry counts
/// of two data component tables: one that records the owner GameObject of each data component, and one of the managed types
/// of data components. No examined file contains data components, so the layout of their entries is unknown.
/// When a count is not zero, the bytes from the counts to the end of the metadata are kept as they are, and the UserInformation string is not read.
/// Nothing there is needed to load the objects.
/// </para>
/// <para>
/// No generation 27 file has been examined. Its bytes are interpreted only when they match the layout of generation 26 (the UserInformation string alone)
/// or of generation 28 (two zero counts, then the UserInformation string). Otherwise they are kept as they are.
/// </para>
/// </remarks>
public sealed class DataComponentMetadata
{
	/// <summary>
	/// The metadata of a file without data components.
	/// </summary>
	public static DataComponentMetadata Empty { get; } = new(0, 0, false, null);

	private DataComponentMetadata(int ownerCount, int typeCount, bool hasCounts, byte[]? unparsedBytes)
	{
		OwnerCount = ownerCount;
		TypeCount = typeCount;
		HasCounts = hasCounts;
		UnparsedBytes = unparsedBytes;
	}

	/// <summary>
	/// The first count: most likely the number of data components whose owner GameObject the file records.
	/// </summary>
	public int OwnerCount { get; }

	/// <summary>
	/// The second count: most likely the number of managed data component types.
	/// </summary>
	public int TypeCount { get; }

	/// <summary>
	/// Whether the counts are present. Always true for generation 28 and later.
	/// </summary>
	/// <remarks>
	/// For generation 27, this records which known layout the file matched. A new generation 27 file uses the generation 26 layout.
	/// </remarks>
	public bool HasCounts { get; }

	/// <summary>
	/// The bytes from the end of the shared subtree table to the end of the metadata, when they could not be interpreted.
	/// </summary>
	/// <remarks>
	/// They are written back unchanged, so a file round-trips exactly. The UserInformation string is part of them.
	/// </remarks>
	public byte[]? UnparsedBytes { get; }

	/// <summary>
	/// Whether the bytes could not be interpreted, so the file's data component tables and user information were not read.
	/// </summary>
	[MemberNotNullWhen(true, nameof(UnparsedBytes))]
	public bool IsUnparsed => UnparsedBytes is not null;

	/// <summary>
	/// Describes why the bytes could not be interpreted, for diagnostics.
	/// </summary>
	public string Describe(FormatVersion generation)
	{
		if (!IsUnparsed)
		{
			return $"no data component tables (generation {(int)generation})";
		}
		if (generation < FormatVersion.DataComponentTables)
		{
			return $"{UnparsedBytes.Length} bytes after the shared subtree table that match no known layout (generation {(int)generation})";
		}
		return OwnerCount == 0 && TypeCount == 0
			? $"empty data component tables followed by {UnparsedBytes.Length} bytes that match no known layout (generation {(int)generation})"
			: $"data component tables with {OwnerCount} owner and {TypeCount} type entries, whose layout is unknown (generation {(int)generation}, {UnparsedBytes.Length} bytes kept)";
	}

	internal static DataComponentMetadata Read(SerializedReader reader, long metadataEnd, out Utf8String userInformation)
	{
		long start = reader.BaseStream.Position;
		if (metadataEnd <= start || metadataEnd > reader.BaseStream.Length)
		{
			throw new InvalidDataException($"The metadata ends at {metadataEnd}, before its data component tables at {start}.");
		}
		return reader.Generation >= FormatVersion.DataComponentTables
			? ReadTables(reader, start, metadataEnd, out userInformation)
			: ReadUnexaminedGeneration(reader, start, metadataEnd, out userInformation);
	}

	private static DataComponentMetadata ReadTables(SerializedReader reader, long start, long metadataEnd, out Utf8String userInformation)
	{
		int ownerCount = reader.ReadInt32();
		int typeCount = reader.ReadInt32();
		if (ownerCount == 0 && typeCount == 0)
		{
			userInformation = reader.ReadStringZeroTerm();
			if (reader.BaseStream.Position == metadataEnd)
			{
				return new(0, 0, true, null);
			}
			// Bytes this layout does not explain follow the UserInformation string, so none of it can be trusted.
		}

		userInformation = Utf8String.Empty;
		return new(ownerCount, typeCount, true, ReadRemainder(reader, start, metadataEnd));
	}

	private static DataComponentMetadata ReadUnexaminedGeneration(SerializedReader reader, long start, long metadataEnd, out Utf8String userInformation)
	{
		byte[] bytes = ReadRemainder(reader, start, metadataEnd);
		int stringStart;
		bool hasCounts;
		if (IsZeroTerminatedString(bytes, 0))
		{
			stringStart = 0;
			hasCounts = false;
		}
		else if (bytes.Length > 8 && bytes.AsSpan(0, 8).IndexOfAnyExcept((byte)0) < 0 && IsZeroTerminatedString(bytes, 8))
		{
			stringStart = 8;
			hasCounts = true;
		}
		else
		{
			userInformation = Utf8String.Empty;
			return new(0, 0, false, bytes);
		}

		reader.BaseStream.Position = start + stringStart;
		userInformation = reader.ReadStringZeroTerm();
		reader.BaseStream.Position = metadataEnd;
		return hasCounts ? new(0, 0, true, null) : Empty;
	}

	private static byte[] ReadRemainder(SerializedReader reader, long start, long metadataEnd)
	{
		reader.BaseStream.Position = start;
		byte[] bytes = new byte[checked((int)(metadataEnd - start))];
		reader.BaseStream.ReadExactly(bytes);
		return bytes;
	}

	/// <summary>
	/// Whether the bytes from <paramref name="offset"/> are one string with a single terminating zero at the very end.
	/// </summary>
	private static bool IsZeroTerminatedString(byte[] bytes, int offset)
	{
		return bytes.Length > offset && bytes[^1] == 0 && bytes.AsSpan(offset, bytes.Length - offset - 1).IndexOf((byte)0) < 0;
	}

	internal void Write(SerializedWriter writer, Utf8String userInformation)
	{
		if (IsUnparsed)
		{
			writer.Write(UnparsedBytes);
			return;
		}
		if (HasCounts || writer.Generation >= FormatVersion.DataComponentTables)
		{
			writer.Write(0);
			writer.Write(0);
		}
		writer.WriteStringZeroTerm(userInformation);
	}
}
