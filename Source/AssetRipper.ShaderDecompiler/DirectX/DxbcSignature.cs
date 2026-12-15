using System.Buffers.Binary;
using System.Text;

namespace AssetRipper.ShaderDecompiler.DirectX;

/// <summary>
/// An input, output or patch constant signature.
/// </summary>
/// <remarks>
/// Layouts by chunk: ISGN/OSGN/PCSG use 24-byte elements; OSG5 prefixes each element with its stream (28 bytes);
/// ISG1/OSG1/PSG1 add the stream before and the minimum precision after (32 bytes).
/// Name offsets are relative to the start of the chunk payload.
/// </remarks>
internal sealed class DxbcSignature
{
	private DxbcSignature(IReadOnlyList<DxbcSignatureElement> elements)
	{
		Elements = elements;
	}

	/// <summary>
	/// A signature with no elements.
	/// </summary>
	public static DxbcSignature Empty { get; } = new([]);

	/// <summary>
	/// The elements in declaration order.
	/// </summary>
	public IReadOnlyList<DxbcSignatureElement> Elements { get; }

	/// <summary>
	/// Parses a signature chunk.
	/// </summary>
	/// <param name="data">The chunk payload.</param>
	/// <param name="chunkName">The chunk identifier, which selects the element layout.</param>
	public static DxbcSignature Parse(byte[] data, string chunkName)
	{
		bool hasStream = chunkName is "OSG5" or "ISG1" or "OSG1" or "PSG1";
		bool hasMinPrecision = chunkName is "ISG1" or "OSG1" or "PSG1";
		int elementSize = 24 + (hasStream ? 4 : 0) + (hasMinPrecision ? 4 : 0);

		ReadOnlySpan<byte> span = data;
		if (span.Length < 8)
		{
			throw new DxbcException($"{chunkName} chunk is too short.");
		}
		uint count = BinaryPrimitives.ReadUInt32LittleEndian(span);
		uint firstElement = BinaryPrimitives.ReadUInt32LittleEndian(span[4..]);
		if (firstElement > span.Length || count > (span.Length - firstElement) / (uint)elementSize)
		{
			throw new DxbcException($"{chunkName} chunk declares {count} elements that do not fit in {span.Length} bytes.");
		}

		DxbcSignatureElement[] elements = new DxbcSignatureElement[count];
		int offset = (int)firstElement;
		for (int i = 0; i < elements.Length; i++)
		{
			int stream = 0;
			if (hasStream)
			{
				stream = BinaryPrimitives.ReadInt32LittleEndian(span[offset..]);
				offset += 4;
			}
			int nameOffset = BinaryPrimitives.ReadInt32LittleEndian(span[offset..]);
			int semanticIndex = BinaryPrimitives.ReadInt32LittleEndian(span[(offset + 4)..]);
			int systemValue = BinaryPrimitives.ReadInt32LittleEndian(span[(offset + 8)..]);
			int componentType = BinaryPrimitives.ReadInt32LittleEndian(span[(offset + 12)..]);
			int register = BinaryPrimitives.ReadInt32LittleEndian(span[(offset + 16)..]);
			byte mask = span[offset + 20];
			byte readWriteMask = span[offset + 21];
			offset += 24;
			int minPrecision = 0;
			if (hasMinPrecision)
			{
				minPrecision = BinaryPrimitives.ReadInt32LittleEndian(span[offset..]);
				offset += 4;
			}
			string name = ReadName(span, nameOffset, chunkName);
			elements[i] = new DxbcSignatureElement(name, semanticIndex, systemValue, componentType, register, mask, readWriteMask, stream, minPrecision);
		}
		return new DxbcSignature(elements);
	}

	/// <summary>
	/// Reads a zero-terminated ASCII string at <paramref name="offset"/>.
	/// </summary>
	public static string ReadName(ReadOnlySpan<byte> span, int offset, string chunkName)
	{
		if (offset < 0 || offset >= span.Length)
		{
			throw new DxbcException($"{chunkName} name offset {offset} is outside the chunk.");
		}
		ReadOnlySpan<byte> rest = span[offset..];
		int length = rest.IndexOf((byte)0);
		if (length < 0)
		{
			length = rest.Length;
		}
		return Encoding.ASCII.GetString(rest[..length]);
	}
}
