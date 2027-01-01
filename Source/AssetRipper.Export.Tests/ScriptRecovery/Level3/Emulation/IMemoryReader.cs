using System.Buffers.Binary;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emulation;

/// <summary>
/// Reads the memory of the emulated process, as it is now or as it was after an earlier run.
/// </summary>
internal interface IMemoryReader
{
	/// <summary>
	/// Reads bytes.
	/// </summary>
	/// <param name="address">Where they start.</param>
	/// <param name="target">Gets the bytes.</param>
	void Read(ulong address, Span<byte> target);
}

/// <summary>
/// Reads numbers.
/// </summary>
internal static class MemoryReaderExtensions
{
	/// <summary>
	/// Reads a number of 4 bytes.
	/// </summary>
	public static int ReadInt32(this IMemoryReader memory, ulong address)
	{
		Span<byte> bytes = stackalloc byte[sizeof(int)];
		memory.Read(address, bytes);
		return BinaryPrimitives.ReadInt32LittleEndian(bytes);
	}

	/// <summary>
	/// Reads an address.
	/// </summary>
	public static ulong ReadAddress(this IMemoryReader memory, ulong address)
	{
		Span<byte> bytes = stackalloc byte[sizeof(ulong)];
		memory.Read(address, bytes);
		return BinaryPrimitives.ReadUInt64LittleEndian(bytes);
	}

	/// <summary>
	/// Reads bytes into a new array.
	/// </summary>
	public static byte[] ReadBytes(this IMemoryReader memory, ulong address, int length)
	{
		byte[] result = new byte[length];
		memory.Read(address, result);
		return result;
	}
}
