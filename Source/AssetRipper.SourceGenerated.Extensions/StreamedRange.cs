using AssetRipper.Assets.Collections;
using AssetRipper.IO.Files.ResourceFiles;
using AssetRipper.SourceGenerated.Subclasses.StreamingInfo;

namespace AssetRipper.SourceGenerated.Extensions;

/// <summary>
/// Reads a part of the data that an asset has in another file, for example one level of a texture.
/// </summary>
public static class StreamedRange
{
	/// <summary>
	/// Fills <paramref name="destination"/> with the data that begins at <paramref name="start"/>.
	/// </summary>
	/// <param name="info">Where the asset has its data.</param>
	/// <param name="collection">The collection of the asset.</param>
	/// <param name="start">The first byte, counted from the start of the data of this asset.</param>
	/// <param name="destination">Gets the bytes. Its length is the length of the part.</param>
	/// <returns>False when the part is not completely inside of the data, or the other file is missing or too short.</returns>
	public static bool TryReadRange(this IStreamingInfo info, AssetCollection collection, long start, Span<byte> destination)
	{
		if (!info.IsSet() || start < 0 || destination.Length > info.Size - start)
		{
			return false;
		}

		ulong offset = info.GetOffset();
		if (collection.Bundle.ResolveResource(info.Path.String) is not { } file || offset > (ulong)file.Stream.Length || start + destination.Length > file.Stream.Length - (long)offset)
		{
			return false;
		}

		file.ReadAt((long)offset + start, destination);
		return true;
	}
}
