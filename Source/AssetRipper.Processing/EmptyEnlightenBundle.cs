using AssetRipper.IO.Files.BundleFiles;
using AssetRipper.IO.Files.BundleFiles.FileStream;
using AssetRipper.SourceGenerated.Classes.ClassID_1120;

namespace AssetRipper.Processing;

/// <summary>
/// The empty asset bundle that Unity stores in a <see cref="ILightingDataAsset"/> without realtime global illumination.
/// </summary>
/// <remarks>
/// The original files of Unity 2020.3, 2021.3, 2022.3 and 6000.0 to 6000.5 all have the same form: the list of the blocks is compressed and
/// at the end of the file, although there are no blocks and no files to list.
/// </remarks>
internal static class EmptyEnlightenBundle
{
	/// <summary>
	/// A hash with 16 bytes, the number of blocks and the number of files, all of them zero.
	/// </summary>
	private const int UncompressedBlocksInfoSize = 24;
	/// <summary>
	/// What LZ4 makes of 24 zeros.
	/// </summary>
	private const int CompressedBlocksInfoSize = 10;
	private const int BlocksInfoAlignment = 16;

	/// <summary>
	/// Sets the sizes and flags in the header of an empty bundle.
	/// </summary>
	/// <param name="header">A header that has its versions already, because its size depends on them.</param>
	public static void SetBlocksInfo(FileStreamBundleHeader header)
	{
		header.Flags = BundleFlags.BlocksInfoAtTheEnd | BundleFlags.BlocksAndDirectoryInfoCombined;
		header.CompressionType = CompressionType.Lz4HC;
		header.UncompressedBlocksInfoSize = UncompressedBlocksInfoSize;
		header.CompressedBlocksInfoSize = CompressedBlocksInfoSize;

		using MemoryStream stream = new();
		header.Write(stream);
		long alignedHeaderSize = (stream.Position + BlocksInfoAlignment - 1) / BlocksInfoAlignment * BlocksInfoAlignment;
		header.Size = alignedHeaderSize + CompressedBlocksInfoSize;
	}
}
