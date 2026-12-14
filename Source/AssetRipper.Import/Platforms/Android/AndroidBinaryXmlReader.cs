using System.Buffers.Binary;
using System.Text;

namespace AssetRipper.Import.Platforms.Android;

/// <summary>
/// Reads the root element of Android binary XML (AXML), the compiled form of <c>AndroidManifest.xml</c> inside an APK.
/// </summary>
/// <remarks>
/// Only the string pool (UTF-8 or UTF-16), the resource map and the first start element are decoded, which is all
/// that is needed to identify an application. Every offset and length is checked against the input before it is
/// used, so malformed or truncated input produces a failure message instead of an exception.
/// </remarks>
public static class AndroidBinaryXmlReader
{
	private const ushort XmlChunkType = 0x0003;
	private const ushort StringPoolChunkType = 0x0001;
	private const ushort ResourceMapChunkType = 0x0180;
	private const ushort StartElementChunkType = 0x0102;
	private const int ChunkHeaderSize = 8;
	private const int StringPoolHeaderSize = 28;
	private const int NodeHeaderSize = 16;
	private const int AttributeExtensionSize = 20;
	private const int MinimumAttributeSize = 20;
	private const uint Utf8Flag = 0x100;

	/// <summary>
	/// Reads the first element of a binary XML document.
	/// </summary>
	/// <param name="data">The whole document.</param>
	/// <param name="element">The root element, when reading succeeds.</param>
	/// <param name="error">Why reading failed, when it fails.</param>
	/// <returns><see langword="true"/> if the root element was read.</returns>
	public static bool TryReadRootElement(ReadOnlySpan<byte> data, [NotNullWhen(true)] out AndroidXmlElement? element, [NotNullWhen(false)] out string? error)
	{
		element = null;
		if (data.Length < ChunkHeaderSize)
		{
			error = "The data is too short to be binary XML.";
			return false;
		}

		ushort type = ReadUInt16(data, 0);
		int headerSize = ReadUInt16(data, 2);
		uint declaredSize = ReadUInt32(data, 4);
		if (type != XmlChunkType)
		{
			error = $"The data does not start with a binary XML header (chunk type 0x{type:X4}).";
			return false;
		}
		if (headerSize < ChunkHeaderSize || declaredSize < (uint)headerSize || declaredSize > (uint)data.Length)
		{
			error = "The binary XML header is malformed or the data is truncated.";
			return false;
		}

		ReadOnlySpan<byte> document = data[..(int)declaredSize];
		string?[]? strings = null;
		uint[] resourceIds = [];
		int offset = headerSize;
		while (document.Length - offset >= ChunkHeaderSize)
		{
			ushort chunkType = ReadUInt16(document, offset);
			int chunkHeaderSize = ReadUInt16(document, offset + 2);
			uint chunkSize = ReadUInt32(document, offset + 4);
			if (chunkHeaderSize < ChunkHeaderSize || chunkSize < (uint)chunkHeaderSize || chunkSize > (uint)(document.Length - offset))
			{
				error = $"The chunk at offset {offset} is malformed or truncated.";
				return false;
			}

			ReadOnlySpan<byte> chunk = document.Slice(offset, (int)chunkSize);
			switch (chunkType)
			{
				case StringPoolChunkType when strings is null:
					if (!TryReadStringPool(chunk, chunkHeaderSize, out strings, out error))
					{
						return false;
					}
					break;
				case ResourceMapChunkType:
					resourceIds = ReadResourceMap(chunk, chunkHeaderSize);
					break;
				case StartElementChunkType:
					return TryReadStartElement(chunk, chunkHeaderSize, strings, resourceIds, out element, out error);
			}

			// A chunk is at least as large as its header, so the loop always advances.
			offset += (int)chunkSize;
		}

		error = "The document has no elements.";
		return false;
	}

	private static bool TryReadStringPool(ReadOnlySpan<byte> chunk, int headerSize, [NotNullWhen(true)] out string?[]? strings, [NotNullWhen(false)] out string? error)
	{
		strings = null;
		if (headerSize < StringPoolHeaderSize)
		{
			error = "The string pool header is too short.";
			return false;
		}

		uint stringCount = ReadUInt32(chunk, 8);
		uint flags = ReadUInt32(chunk, 16);
		uint stringsStart = ReadUInt32(chunk, 20);
		uint stylesStart = ReadUInt32(chunk, 24);

		long offsetsEnd = headerSize + (long)stringCount * sizeof(uint);
		if (offsetsEnd > chunk.Length)
		{
			error = "The string pool offsets extend past the end of the chunk.";
			return false;
		}
		if (stringCount == 0)
		{
			strings = [];
			error = null;
			return true;
		}
		if (stringsStart > (uint)chunk.Length)
		{
			error = "The string pool data starts past the end of the chunk.";
			return false;
		}

		// String data ends where the style data begins, or at the end of the chunk when there are no styles.
		uint stringsEnd = stylesStart > stringsStart && stylesStart <= (uint)chunk.Length ? stylesStart : (uint)chunk.Length;
		ReadOnlySpan<byte> stringData = chunk[(int)stringsStart..(int)stringsEnd];
		bool utf8 = (flags & Utf8Flag) != 0;

		strings = new string?[stringCount];
		for (int i = 0; i < strings.Length; i++)
		{
			uint stringOffset = ReadUInt32(chunk, headerSize + i * sizeof(uint));
			strings[i] = utf8 ? DecodeUtf8(stringData, stringOffset) : DecodeUtf16(stringData, stringOffset);
		}

		error = null;
		return true;
	}

	/// <summary>
	/// Decodes a UTF-16 pool string: a 16-bit length (two when the high bit is set), the code units and a terminator.
	/// </summary>
	private static string? DecodeUtf16(ReadOnlySpan<byte> data, uint offset)
	{
		long position = offset;
		if (position + sizeof(ushort) > data.Length)
		{
			return null;
		}
		int length = ReadUInt16(data, (int)position);
		position += sizeof(ushort);
		if ((length & 0x8000) != 0)
		{
			if (position + sizeof(ushort) > data.Length)
			{
				return null;
			}
			length = ((length & 0x7FFF) << 16) | ReadUInt16(data, (int)position);
			position += sizeof(ushort);
		}

		long byteLength = (long)length * sizeof(char);
		if (position + byteLength > data.Length)
		{
			return null;
		}
		return Encoding.Unicode.GetString(data.Slice((int)position, (int)byteLength));
	}

	/// <summary>
	/// Decodes a UTF-8 pool string: the UTF-16 length, the UTF-8 byte length (each one or two bytes), the bytes and a terminator.
	/// </summary>
	private static string? DecodeUtf8(ReadOnlySpan<byte> data, uint offset)
	{
		if (offset >= (uint)data.Length)
		{
			return null;
		}

		int position = (int)offset;
		if (!TryReadUtf8Length(data, ref position, out _) || !TryReadUtf8Length(data, ref position, out int byteLength))
		{
			return null;
		}
		if ((long)position + byteLength > data.Length)
		{
			return null;
		}
		return Encoding.UTF8.GetString(data.Slice(position, byteLength));
	}

	private static bool TryReadUtf8Length(ReadOnlySpan<byte> data, ref int position, out int length)
	{
		length = 0;
		if (position >= data.Length)
		{
			return false;
		}
		int first = data[position++];
		if ((first & 0x80) == 0)
		{
			length = first;
			return true;
		}
		if (position >= data.Length)
		{
			return false;
		}
		length = ((first & 0x7F) << 8) | data[position++];
		return true;
	}

	private static uint[] ReadResourceMap(ReadOnlySpan<byte> chunk, int headerSize)
	{
		uint[] ids = new uint[(chunk.Length - headerSize) / sizeof(uint)];
		for (int i = 0; i < ids.Length; i++)
		{
			ids[i] = ReadUInt32(chunk, headerSize + i * sizeof(uint));
		}
		return ids;
	}

	private static bool TryReadStartElement(ReadOnlySpan<byte> chunk, int headerSize, string?[]? strings, uint[] resourceIds, [NotNullWhen(true)] out AndroidXmlElement? element, [NotNullWhen(false)] out string? error)
	{
		element = null;
		if (strings is null)
		{
			error = "The first element appears before the string pool.";
			return false;
		}
		if (headerSize < NodeHeaderSize || chunk.Length - headerSize < AttributeExtensionSize)
		{
			error = "The start element chunk is too short.";
			return false;
		}

		int extension = headerSize;
		uint nameIndex = ReadUInt32(chunk, extension + 4);
		int attributeStart = ReadUInt16(chunk, extension + 8);
		int attributeSize = ReadUInt16(chunk, extension + 10);
		int attributeCount = ReadUInt16(chunk, extension + 12);

		if (attributeCount > 0)
		{
			if (attributeSize < MinimumAttributeSize)
			{
				error = "The attribute size is too small.";
				return false;
			}
			long attributesEnd = (long)extension + attributeStart + (long)attributeCount * attributeSize;
			if (attributesEnd > chunk.Length)
			{
				error = "The attributes extend past the end of the start element chunk.";
				return false;
			}
		}

		List<AndroidXmlAttribute> attributes = new(attributeCount);
		for (int i = 0; i < attributeCount; i++)
		{
			// The bounds check above guarantees that this offset and the 20 bytes after it are inside the chunk.
			int position = extension + attributeStart + i * attributeSize;
			uint namespaceIndex = ReadUInt32(chunk, position);
			uint attributeNameIndex = ReadUInt32(chunk, position + 4);
			uint rawValueIndex = ReadUInt32(chunk, position + 8);
			byte dataType = chunk[position + 15];
			uint data = ReadUInt32(chunk, position + 16);

			attributes.Add(new AndroidXmlAttribute(
				GetString(strings, namespaceIndex),
				GetString(strings, attributeNameIndex),
				attributeNameIndex < (uint)resourceIds.Length ? resourceIds[attributeNameIndex] : 0,
				GetString(strings, rawValueIndex),
				dataType,
				data,
				dataType == AndroidXmlAttribute.TypeString ? GetString(strings, data) : null));
		}

		element = new AndroidXmlElement(GetString(strings, nameIndex), attributes);
		error = null;
		return true;
	}

	/// <summary>
	/// Looks up a pool string. Missing references (0xFFFFFFFF) and out-of-range indices give <see langword="null"/>.
	/// </summary>
	private static string? GetString(string?[] strings, uint index)
	{
		return index < (uint)strings.Length ? strings[index] : null;
	}

	private static ushort ReadUInt16(ReadOnlySpan<byte> data, int offset)
	{
		return BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(offset, sizeof(ushort)));
	}

	private static uint ReadUInt32(ReadOnlySpan<byte> data, int offset)
	{
		return BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(offset, sizeof(uint)));
	}
}
