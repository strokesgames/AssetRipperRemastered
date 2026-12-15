using System.Text;

namespace AssetRipper.Export.Tests.AndroidImport;

/// <summary>
/// Builds Android binary XML (AXML) documents with one element, the way aapt2 lays them out.
/// </summary>
internal sealed class BinaryXmlBuilder
{
	public const uint NoIndex = 0xFFFFFFFF;

	private readonly List<string> strings = [];
	private readonly List<uint> resourceIds = [];
	private readonly bool utf8;

	public BinaryXmlBuilder(bool useUtf8)
	{
		utf8 = useUtf8;
	}

	/// <summary>
	/// Whether to write the resource map chunk.
	/// </summary>
	public bool WriteResourceMap { get; set; } = true;

	/// <summary>
	/// Adds an attribute name that has a resource id. These must be added before any other string, because the
	/// resource map covers the first strings of the pool.
	/// </summary>
	public uint AddAttributeName(string name, uint resourceId)
	{
		if (strings.Count != resourceIds.Count)
		{
			throw new InvalidOperationException("Attribute names with resource ids must come first.");
		}
		strings.Add(name);
		resourceIds.Add(resourceId);
		return (uint)(strings.Count - 1);
	}

	/// <summary>
	/// Adds a string, or returns the index of an equal string that has no resource id.
	/// </summary>
	public uint AddString(string value)
	{
		for (int i = resourceIds.Count; i < strings.Count; i++)
		{
			if (strings[i] == value)
			{
				return (uint)i;
			}
		}
		strings.Add(value);
		return (uint)(strings.Count - 1);
	}

	/// <summary>
	/// Writes the document: header, string pool, resource map, namespace start, the element and its end chunks.
	/// </summary>
	public byte[] Build(uint elementName, IReadOnlyList<AttributeData> attributes, uint namespacePrefix = NoIndex, uint namespaceUri = NoIndex)
	{
		using MemoryStream body = new();
		using BinaryWriter writer = new(body);

		WriteStringPool(writer);
		if (WriteResourceMap && resourceIds.Count > 0)
		{
			writer.Write((ushort)0x0180);
			writer.Write((ushort)8);
			writer.Write(8 + resourceIds.Count * 4);
			foreach (uint id in resourceIds)
			{
				writer.Write(id);
			}
		}

		if (namespaceUri != NoIndex)
		{
			WriteNamespaceChunk(writer, 0x0100, namespacePrefix, namespaceUri);
		}

		writer.Write((ushort)0x0102);
		writer.Write((ushort)16);
		writer.Write(16 + 20 + attributes.Count * 20);
		writer.Write(1u);
		writer.Write(NoIndex);
		writer.Write(NoIndex);
		writer.Write(elementName);
		writer.Write((ushort)20);
		writer.Write((ushort)20);
		writer.Write((ushort)attributes.Count);
		writer.Write((ushort)0);
		writer.Write((ushort)0);
		writer.Write((ushort)0);
		foreach (AttributeData attribute in attributes)
		{
			writer.Write(attribute.Namespace);
			writer.Write(attribute.Name);
			writer.Write(attribute.RawValue);
			writer.Write((ushort)8);
			writer.Write((byte)0);
			writer.Write(attribute.DataType);
			writer.Write(attribute.Data);
		}

		writer.Write((ushort)0x0103);
		writer.Write((ushort)16);
		writer.Write(24);
		writer.Write(1u);
		writer.Write(NoIndex);
		writer.Write(NoIndex);
		writer.Write(elementName);

		if (namespaceUri != NoIndex)
		{
			WriteNamespaceChunk(writer, 0x0101, namespacePrefix, namespaceUri);
		}
		writer.Flush();

		byte[] content = body.ToArray();
		using MemoryStream document = new();
		using BinaryWriter header = new(document);
		header.Write((ushort)0x0003);
		header.Write((ushort)8);
		header.Write(8 + content.Length);
		header.Write(content);
		header.Flush();
		return document.ToArray();
	}

	private static void WriteNamespaceChunk(BinaryWriter writer, ushort type, uint prefix, uint uri)
	{
		writer.Write(type);
		writer.Write((ushort)16);
		writer.Write(24);
		writer.Write(1u);
		writer.Write(NoIndex);
		writer.Write(prefix);
		writer.Write(uri);
	}

	private void WriteStringPool(BinaryWriter writer)
	{
		using MemoryStream data = new();
		List<uint> offsets = [];
		foreach (string value in strings)
		{
			offsets.Add((uint)data.Length);
			byte[] encoded = utf8 ? EncodeUtf8(value) : EncodeUtf16(value);
			data.Write(encoded);
		}
		while (data.Length % 4 != 0)
		{
			data.WriteByte(0);
		}

		int headerSize = 28;
		int stringsStart = headerSize + offsets.Count * 4;
		writer.Write((ushort)0x0001);
		writer.Write((ushort)headerSize);
		writer.Write(stringsStart + (int)data.Length);
		writer.Write(offsets.Count);
		writer.Write(0);
		writer.Write(utf8 ? 0x100 : 0);
		writer.Write(stringsStart);
		writer.Write(0);
		foreach (uint offset in offsets)
		{
			writer.Write(offset);
		}
		writer.Write(data.ToArray());
	}

	private static byte[] EncodeUtf16(string value)
	{
		using MemoryStream stream = new();
		using BinaryWriter writer = new(stream);
		if (value.Length >= 0x8000)
		{
			writer.Write((ushort)(0x8000 | (value.Length >> 16)));
			writer.Write((ushort)(value.Length & 0xFFFF));
		}
		else
		{
			writer.Write((ushort)value.Length);
		}
		writer.Write(Encoding.Unicode.GetBytes(value));
		writer.Write((ushort)0);
		writer.Flush();
		return stream.ToArray();
	}

	private static byte[] EncodeUtf8(string value)
	{
		byte[] bytes = Encoding.UTF8.GetBytes(value);
		using MemoryStream stream = new();
		WriteUtf8Length(stream, value.Length);
		WriteUtf8Length(stream, bytes.Length);
		stream.Write(bytes);
		stream.WriteByte(0);
		return stream.ToArray();
	}

	private static void WriteUtf8Length(MemoryStream stream, int length)
	{
		if (length >= 0x80)
		{
			stream.WriteByte((byte)(0x80 | (length >> 8)));
			stream.WriteByte((byte)(length & 0xFF));
		}
		else
		{
			stream.WriteByte((byte)length);
		}
	}

	/// <summary>
	/// One attribute as written: string indices and the typed value.
	/// </summary>
	internal readonly record struct AttributeData(uint Namespace, uint Name, uint RawValue, byte DataType, uint Data);
}
