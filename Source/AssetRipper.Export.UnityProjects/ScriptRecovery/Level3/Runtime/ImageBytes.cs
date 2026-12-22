namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

/// <summary>
/// Reads code whose end is not known.
/// </summary>
internal static class ImageBytes
{
	/// <summary>
	/// Reads as many bytes as there are, up to a maximum.
	/// </summary>
	/// <param name="image">The image.</param>
	/// <param name="address">The address of the first byte.</param>
	/// <param name="maximumLength">The number of bytes that are wanted.</param>
	public static byte[] ReadAvailable(this INativeImage image, ulong address, int maximumLength)
	{
		byte[] bytes = new byte[maximumLength];
		int length = image.ReadAvailable(address, bytes);
		return length == maximumLength ? bytes : bytes[..length];
	}

	/// <summary>
	/// Reads as many bytes as there are, up to the length of a buffer.
	/// </summary>
	/// <param name="image">The image.</param>
	/// <param name="address">The address of the first byte.</param>
	/// <param name="destination">Where to put the bytes. What is behind them has no meaning.</param>
	/// <returns>The number of bytes.</returns>
	public static int ReadAvailable(this INativeImage image, ulong address, Span<byte> destination)
	{
		int length = 0;
		for (int step = destination.Length; step > 0; step /= 2)
		{
			while (length + step <= destination.Length && image.TryRead(address + (ulong)length, destination.Slice(length, step)))
			{
				length += step;
			}
		}
		return length;
	}
}
