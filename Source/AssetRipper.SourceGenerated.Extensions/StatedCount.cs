namespace AssetRipper.SourceGenerated.Extensions;

/// <summary>
/// Checks the counts that an asset states before memory is allocated for them.
/// </summary>
/// <remarks>
/// A damaged one can ask for more memory than there is. That looks like a computer that has run out of memory, which has to end
/// the whole export, although only this asset is damaged.
/// </remarks>
public static class StatedCount
{
	/// <summary>
	/// The largest number of items in a packed vector whose items have no bits, because all of them are the same.
	/// </summary>
	/// <remarks>
	/// Nothing else in the vector limits the number. The bones of a mesh are such a vector when every vertex belongs to the first bone,
	/// so this has to be more than any mesh has vertices.
	/// </remarks>
	private const uint MaxItemsWithoutBits = 1 << 24;

	/// <summary>
	/// Whether a packed vector has the data of its items.
	/// </summary>
	/// <param name="itemCount">The number of items.</param>
	/// <param name="bitSize">The number of bits of each item.</param>
	/// <param name="data">The data of the vector.</param>
	/// <param name="maxItemsWithoutBits">The largest number of items that have no bits, for somebody who knows how many there can be.</param>
	public static bool IsPacked(long itemCount, int bitSize, byte[] data, long maxItemsWithoutBits = MaxItemsWithoutBits)
	{
		return bitSize == 0 ? itemCount <= maxItemsWithoutBits : itemCount * bitSize <= data.Length * 8L;
	}

	/// <summary>
	/// Throws if a packed vector does not have the data of its items.
	/// </summary>
	/// <param name="itemCount">The number of items that are read, including the ones that are passed over.</param>
	/// <param name="bitSize">The number of bits of each item.</param>
	/// <param name="data">The data of the vector.</param>
	/// <exception cref="InvalidDataException">There is less data.</exception>
	public static void ThrowIfNotPacked(long itemCount, int bitSize, byte[] data)
	{
		if (!IsPacked(itemCount, bitSize, data))
		{
			throw new InvalidDataException($"There is not enough data for {itemCount} items of {bitSize} bits.");
		}
	}

	/// <summary>
	/// Throws if there is not at least one byte for each vertex.
	/// </summary>
	/// <exception cref="InvalidDataException">There is less data.</exception>
	public static void ThrowIfFewerBytesThanVertices(long vertexCount, byte[] data)
	{
		if (vertexCount > data.Length)
		{
			throw new InvalidDataException($"There is not enough data for {vertexCount} vertices.");
		}
	}
}
