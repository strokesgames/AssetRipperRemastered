using AssetRipper.IO.Endian;

namespace AssetRipper.IO.Files;

/// <summary>
/// Checks the counts and sizes that a file states before memory is allocated for them.
/// </summary>
/// <remarks>
/// A damaged one can ask for more memory than there is. That looks like a computer that has run out of memory, which has to end
/// the whole load, although only this file is damaged.
/// </remarks>
internal static class StatedSize
{
	/// <summary>
	/// Reads the number of elements that follow in a file.
	/// </summary>
	/// <exception cref="InvalidDataException">There are fewer bytes left than elements, and every element has at least one byte.</exception>
	public static int ReadCount(EndianReader reader)
	{
		int count = reader.ReadInt32();
		if (count < 0)
		{
			throw new InvalidDataException($"A count cannot be negative: {count}.");
		}
		ThrowIfNotLeft(reader.BaseStream, count);
		return count;
	}

	/// <summary>
	/// Throws if a file ends too early.
	/// </summary>
	/// <param name="stream">The file, at the position where the data starts.</param>
	/// <param name="size">The smallest size that the data can have.</param>
	/// <exception cref="InvalidDataException">There are fewer bytes left.</exception>
	public static void ThrowIfNotLeft(Stream stream, long size)
	{
		long left = stream.Length - stream.Position;
		if (size > left)
		{
			throw new InvalidDataException($"The file should have at least {size} more bytes, but it has {left}.");
		}
	}

	/// <summary>
	/// Reads a file that is stored inside of another one.
	/// </summary>
	/// <exception cref="InvalidDataException">The other file ends before the inner one does.</exception>
	public static byte[] ReadInnerFile(Stream stream, long position, long size)
	{
		if (position < 0 || size < 0 || size > stream.Length - position)
		{
			throw new InvalidDataException($"The {size} bytes at {position} are not in the file, which has {stream.Length} bytes.");
		}
		byte[] buffer = new byte[size];
		stream.Position = position;
		stream.ReadExactly(buffer);
		return buffer;
	}

	/// <summary>
	/// Reads the data of an object, as far as it is in the file.
	/// </summary>
	/// <remarks>
	/// The position and the size belong to one object, so a damaged one must not keep the others from being read.
	/// The data is too short then, and only this object fails when it is read.
	/// </remarks>
	/// <param name="stream">The file. Its position changes.</param>
	/// <param name="dataOffset">Where the data of all the objects starts.</param>
	/// <param name="objectOffset">Where the data of this object starts, relative to <paramref name="dataOffset"/>.</param>
	/// <param name="size">The size of the data.</param>
	public static byte[] ReadObjectData(Stream stream, long dataOffset, long objectOffset, int size)
	{
		long position = unchecked(dataOffset + objectOffset);
		if (position < 0 || position > stream.Length || size <= 0)
		{
			return [];
		}
		byte[] data = new byte[Math.Min(size, stream.Length - position)];
		stream.Position = position;
		stream.ReadExactly(data);
		return data;
	}
}
