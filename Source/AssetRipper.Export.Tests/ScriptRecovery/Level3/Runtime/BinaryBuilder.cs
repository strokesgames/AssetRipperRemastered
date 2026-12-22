using System.Buffers.Binary;
using System.Text;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Runtime;

/// <summary>
/// Writes numbers and names at fixed places of a file that is being made.
/// </summary>
internal sealed class BinaryBuilder
{
	private readonly byte[] bytes;

	public BinaryBuilder(int length)
	{
		bytes = new byte[length];
	}

	/// <summary>
	/// The file so far, as an image reads it.
	/// </summary>
	public ReadOnlySpan<byte> GetContent()
	{
		return bytes;
	}

	public BinaryBuilder Byte(int offset, byte value)
	{
		bytes[offset] = value;
		return this;
	}

	public BinaryBuilder Short(int offset, int value)
	{
		BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(offset), (ushort)value);
		return this;
	}

	public BinaryBuilder Int(int offset, uint value)
	{
		BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(offset), value);
		return this;
	}

	public BinaryBuilder Long(int offset, ulong value)
	{
		BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(offset), value);
		return this;
	}

	public BinaryBuilder Name(int offset, string value)
	{
		Encoding.ASCII.GetBytes(value, bytes.AsSpan(offset));
		return this;
	}

	public BinaryBuilder Raw(int offset, params ReadOnlySpan<byte> values)
	{
		values.CopyTo(bytes.AsSpan(offset));
		return this;
	}
}
