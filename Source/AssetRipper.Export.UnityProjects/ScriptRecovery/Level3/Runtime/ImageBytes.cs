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
		int length = 0;
		for (int step = maximumLength; step > 0; step /= 2)
		{
			while (length + step <= maximumLength && image.TryRead(address + (ulong)length, bytes.AsSpan(length, step)))
			{
				length += step;
			}
		}
		return length == maximumLength ? bytes : bytes[..length];
	}
}
