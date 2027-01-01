using AssetRipper.IO.Endian;
using AssetRipper.IO.Files.SerializedFiles;
using AssetRipper.IO.Files.SerializedFiles.Parser;
using AssetRipper.IO.Files.SerializedFiles.Parser.TypeTrees;
using AssetRipper.Primitives;

namespace AssetRipper.IO.Files.Tests;

/// <summary>
/// A damaged number in a serialized file is never taken for a computer that has run out of memory, which would end the load of the
/// whole game instead of leaving out the file.
/// </summary>
internal class DamagedMetadataTests
{
	/// <summary>
	/// Tries every place in the file, because each number in it could be a count or a size.
	/// </summary>
	/// <param name="generation">The format of the file.</param>
	/// <param name="blobVersion">The format of the type trees, if it is stored on its own.</param>
	[Test]
	[Arguments(FormatVersion.Unknown_9, 0u)]
	[Arguments(FormatVersion.HasTypeTreeHashes, 0u)]
	[Arguments(FormatVersion.RefactorTypeData, 0u)]
	[Arguments(FormatVersion.StoresTypeDependencies, 0u)]
	[Arguments(FormatVersion.LargeFilesSupport, 0u)]
	[Arguments(FormatVersion.ExtractedTypeTreeSupport, 23u)]
	[Arguments(FormatVersion.SharedSubtreeSupport, 33u)]
	[Arguments(FormatVersion.DataComponentHideFlagsInPayload, 35u)]
	public async Task ImpossibleNumberAnywhereInTheFileIsNotALackOfMemory(FormatVersion generation, uint blobVersion)
	{
		byte[] file = CreateFile(generation, blobVersion);
		SerializedFile intact = (SerializedFile)SchemeReader.ReadFile(file, "level0", "level0");
		await Assert.That(intact.Objects.Length).IsEqualTo(1);

		await Assert.That(FindLackOfMemory(file)).IsNull();
	}

	/// <summary>
	/// Gets the first damage that is taken for a lack of memory, or null. The search stops there, because each such file really asks
	/// for the memory, and many of them would fill the page file.
	/// </summary>
	private static string? FindLackOfMemory(byte[] file)
	{
		foreach (string number in new string[] { "FFFFFF7F", "7FFFFFFF", "FFFFFFFF" })
		{
			for (int offset = 0; offset <= file.Length - sizeof(int); offset++)
			{
				byte[] damaged = [.. file];
				Convert.FromHexString(number).CopyTo(damaged, offset);
				if (RunsOutOfMemory(damaged))
				{
					return $"{number} at {offset}";
				}
			}
		}
		return null;
	}

	private static bool RunsOutOfMemory(byte[] file)
	{
		try
		{
			SchemeReader.ReadFile(file, "level0", "level0");
			return false;
		}
		catch (OutOfMemoryException)
		{
			return true;
		}
		catch (Exception)
		{
			// The file is damaged, so it may fail in any other way.
			return false;
		}
	}

	private static byte[] CreateFile(FormatVersion generation, uint blobVersion)
	{
		SerializedType type = new();
		type.TypeID = 49;
		type.ScriptTypeIndex = -1;
		type.TypeDependencies = [0];
		type.OldType.BlobVersion = blobVersion;
		type.OldType.ContentHash = new(1, 2, 3, 4);
		TypeTreeNode node = new("int", "Base", 0, false);
		node.TypeStrOffset = 0x800000DE;
		node.NameStrOffset = 0x80000037;
		type.OldType.Nodes.Add(node);

		SerializedFileBuilder builder = new();
		builder.Generation = generation;
		builder.EndianType = EndianType.LittleEndian;
		builder.HasTypeTree = true;
		builder.Types.Add(type);
		ObjectInfo info = new(type);
		info.FileID = 1;
		info.ObjectData = [1, 2, 3, 4];
		builder.Objects.Add(info);
		FileIdentifier dependency = new();
		dependency.PathName = "sharedassets0.assets";
		dependency.PathNameOrigin = "sharedassets0.assets";
		dependency.AssetPath = Utf8String.Empty;
		builder.Dependencies.Add(dependency);

		using MemoryStream stream = new();
		builder.Build().Write(stream);
		return stream.ToArray();
	}
}
