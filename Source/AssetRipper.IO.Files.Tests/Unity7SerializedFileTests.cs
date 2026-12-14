using AssetRipper.IO.Files.SerializedFiles;
using AssetRipper.IO.Files.SerializedFiles.Parser;
using AssetRipper.IO.Files.SerializedFiles.Parser.TypeTrees;
using AssetRipper.IO.Files.Streams.Smart;
using AssetRipper.Primitives;
using System.Buffers.Binary;
using System.Text;

namespace AssetRipper.IO.Files.Tests;

/// <summary>
/// Serialized file generations 27 to 29, written by Unity 7, and type tree blob version 35.
/// </summary>
/// <remarks>
/// The byte fixtures are built by hand, independently of the writer, to match the layout of real Unity 7 files:
/// the generation 26 metadata followed by two 32-bit data component counts and the UserInformation string.
/// </remarks>
internal class Unity7SerializedFileTests
{
	private const uint StandaloneWin64Player = 19;
	private const int SharedSubtreeReference = 0x20;
	private static readonly byte[] ObjectData = [0x2A, 0x00, 0x00, 0x00];

	[Test]
	[Arguments(FormatVersion.Unity7EarlyAlpha)]
	[Arguments(FormatVersion.DataComponentTables)]
	[Arguments(FormatVersion.DataComponentTablesRevision)]
	public async Task GenerationIsRecognizedAsASerializedFile(FormatVersion generation)
	{
		byte[] file = BuildFile(generation, [0, 0, 0, 0, 0, 0, 0, 0, 0]);
		using SmartStream stream = SmartStream.CreateMemory(file);
		await Assert.That(SerializedFile.IsSerializedFile(stream)).IsTrue();
	}

	[Test]
	public async Task GenerationAfterTheKnownOnesIsNotRecognized()
	{
		byte[] file = BuildFile(FormatVersion.DataComponentTablesRevision, [0, 0, 0, 0, 0, 0, 0, 0, 0]);
		BinaryPrimitives.WriteInt32BigEndian(file.AsSpan(8), 30);
		using SmartStream stream = SmartStream.CreateMemory(file);
		await Assert.That(SerializedFile.IsSerializedFile(stream)).IsFalse();
	}

	[Test]
	[Arguments(FormatVersion.DataComponentTables)]
	[Arguments(FormatVersion.DataComponentTablesRevision)]
	public async Task EmptyDataComponentTablesAreReadAndWrittenBackExactly(FormatVersion generation)
	{
		byte[] file = BuildFile(generation, [0, 0, 0, 0, 0, 0, 0, 0, .. "info"u8, 0]);
		SerializedFile read = Read(file);
		using (Assert.Multiple())
		{
			await Assert.That(read.Generation).IsEqualTo(generation);
			await Assert.That(read.Version).IsEqualTo(new UnityVersion(7000, 0, 0, UnityVersionType.Alpha, 23));
			await Assert.That(read.DataComponents.IsUnparsed).IsFalse();
			await Assert.That(read.DataComponents.HasCounts).IsTrue();
			await Assert.That(read.UserInformation.ToString()).IsEqualTo("info");
			await Assert.That(read.Objects.Length).IsEqualTo(1);
			await Assert.That(read.Objects[0].ObjectData.SequenceEqual(ObjectData)).IsTrue();
			await Assert.That(Write(read).SequenceEqual(file)).IsTrue().Because("the 8 bytes of the data component tables must survive a round trip");
		}
	}

	[Test]
	public async Task NonEmptyDataComponentTablesAreKeptAsRawBytes()
	{
		byte[] tail = [2, 0, 0, 0, 1, 0, 0, 0, 0xAA, 0xBB, 0xCC, 0x00];
		byte[] file = BuildFile(FormatVersion.DataComponentTablesRevision, tail);
		SerializedFile read = Read(file);
		using (Assert.Multiple())
		{
			await Assert.That(read.DataComponents.IsUnparsed).IsTrue();
			await Assert.That(read.DataComponents.OwnerCount).IsEqualTo(2);
			await Assert.That(read.DataComponents.TypeCount).IsEqualTo(1);
			await Assert.That(read.DataComponents.UnparsedBytes!.SequenceEqual(tail)).IsTrue();
			await Assert.That(read.UserInformation.ToString()).IsEqualTo("");
			await Assert.That(read.Objects[0].ObjectData.SequenceEqual(ObjectData)).IsTrue().Because("nothing after the shared subtree table is needed to load objects");
			await Assert.That(Write(read).SequenceEqual(file)).IsTrue();
		}
	}

	[Test]
	public async Task BytesAfterTheUserInformationAreKeptAsRawBytes()
	{
		byte[] tail = [0, 0, 0, 0, 0, 0, 0, 0, 0, 0x01, 0x02, 0x03];
		byte[] file = BuildFile(FormatVersion.DataComponentTables, tail);
		SerializedFile read = Read(file);
		using (Assert.Multiple())
		{
			await Assert.That(read.DataComponents.IsUnparsed).IsTrue();
			await Assert.That(read.DataComponents.Describe(read.Generation)).Contains("match no known layout");
			await Assert.That(Write(read).SequenceEqual(file)).IsTrue();
		}
	}

	[Test]
	public async Task GenerationTwentySevenWithTheGenerationTwentySixLayoutIsInterpreted()
	{
		byte[] file = BuildFile(FormatVersion.Unity7EarlyAlpha, [.. "info"u8, 0]);
		SerializedFile read = Read(file);
		using (Assert.Multiple())
		{
			await Assert.That(read.DataComponents.IsUnparsed).IsFalse();
			await Assert.That(read.DataComponents.HasCounts).IsFalse();
			await Assert.That(read.UserInformation.ToString()).IsEqualTo("info");
			await Assert.That(Write(read).SequenceEqual(file)).IsTrue();
		}
	}

	[Test]
	public async Task GenerationTwentySevenWithTheGenerationTwentyEightLayoutIsInterpreted()
	{
		byte[] file = BuildFile(FormatVersion.Unity7EarlyAlpha, [0, 0, 0, 0, 0, 0, 0, 0, .. "info"u8, 0]);
		SerializedFile read = Read(file);
		using (Assert.Multiple())
		{
			await Assert.That(read.DataComponents.IsUnparsed).IsFalse();
			await Assert.That(read.DataComponents.HasCounts).IsTrue();
			await Assert.That(read.UserInformation.ToString()).IsEqualTo("info");
			await Assert.That(Write(read).SequenceEqual(file)).IsTrue();
		}
	}

	[Test]
	public async Task GenerationTwentySevenWithAnUnknownLayoutIsKeptAsRawBytes()
	{
		byte[] tail = [0, 0, 0, 0, 0];
		byte[] file = BuildFile(FormatVersion.Unity7EarlyAlpha, tail);
		SerializedFile read = Read(file);
		using (Assert.Multiple())
		{
			await Assert.That(read.DataComponents.IsUnparsed).IsTrue().Because("a single 32-bit count is a guess, so it must not be interpreted");
			await Assert.That(read.DataComponents.UnparsedBytes!.SequenceEqual(tail)).IsTrue();
			await Assert.That(read.Objects[0].ObjectData.SequenceEqual(ObjectData)).IsTrue();
			await Assert.That(Write(read).SequenceEqual(file)).IsTrue();
		}
	}

	[Test]
	public async Task WriterEmitsTwoZeroCountsBeforeTheUserInformation()
	{
		SerializedFileBuilder builder = CreateBuilder(FormatVersion.DataComponentTablesRevision, false);
		builder.Version = new UnityVersion(7000, 0, 0, UnityVersionType.Alpha, 23);
		builder.Platform = BuildTarget.StandaloneWin64Player;
		builder.UserInformation = "info";
		byte[] written = Write(builder.Build());
		long metadataSize = BinaryPrimitives.ReadInt64BigEndian(written.AsSpan(0x10));
		byte[] metadataTail = written.AsSpan(0x30 + (int)metadataSize - 13, 13).ToArray();
		byte[] expected = [0, 0, 0, 0, 0, 0, 0, 0, .. "info"u8, 0];
		await Assert.That(metadataTail.SequenceEqual(expected)).IsTrue();
	}

	[Test]
	[Arguments(FormatVersion.SharedSubtreeSupport)]
	[Arguments(FormatVersion.Unity7EarlyAlpha)]
	[Arguments(FormatVersion.DataComponentTables)]
	[Arguments(FormatVersion.DataComponentTablesRevision)]
	public async Task BlobVersionThirtyFiveRoundTrips(FormatVersion generation)
	{
		SerializedFileBuilder builder = CreateBuilder(generation, true);
		builder.UserInformation = "tail";
		SerializedType type = CreateType(35);
		type.TypeDependencies = [0];
		type.OldType.ContentHash = new(1, 2, 3, 4);
		type.OldType.Nodes.Add(Node("int", "Base", 0, 0x800000DE, 0x80000037));
		builder.Types.Add(type);
		SerializedTypeReference external = new();
		external.TypeID = -1;
		external.ClassName = "Data";
		external.Namespace = "Game";
		external.AsmName = "Assembly-CSharp";
		external.OldType.ContentHash = new(4, 3, 2, 1);
		builder.RefTypes.Add(external);
		ObjectInfo objectInfo = new(type);
		objectInfo.ObjectData = [42];
		builder.Objects.Add(objectInfo);
		SerializedFile original = builder.Build();

		byte[] written = Write(original);
		SerializedFile read = Read(written);
		using (Assert.Multiple())
		{
			await Assert.That(read.Generation).IsEqualTo(generation);
			await Assert.That(read.Types.ToArray().SequenceEqual(original.Types.ToArray())).IsTrue();
			await Assert.That(read.RefTypes.SequenceEqual(original.RefTypes)).IsTrue();
			await Assert.That(read.Types[0].OldType.BlobVersion).IsEqualTo(35u);
			await Assert.That(read.UserInformation.ToString()).IsEqualTo("tail");
			await Assert.That(Write(read).SequenceEqual(written)).IsTrue();
		}
	}

	[Test]
	public async Task BlobVersionThirtyFourIsRejected()
	{
		SerializedFileBuilder builder = CreateBuilder(FormatVersion.DataComponentTablesRevision, true);
		SerializedType type = CreateType(34);
		type.OldType.Nodes.Add(Node("int", "Base", 0, 0x800000DE, 0x80000037));
		builder.Types.Add(type);
		SerializedFile file = builder.Build();
		await Assert.That(() => Write(file)).Throws<NotSupportedException>().Because("version 34 was never seen, so its layout is a guess");
	}

	[Test]
	public async Task SharedSubtreeNodesInheritTheFlagsOfTheReferencingNodeInBlobVersionThirtyFive()
	{
		List<TypeTreeNode> nodes = ExpandNestedSubtrees(35);
		const TransferMetaFlags Inherited = TransferMetaFlags.HideInEditor | TransferMetaFlags.TransferUsingFlowMappingStyle;
		using (Assert.Multiple())
		{
			await Assert.That(nodes.Select(n => (n.Name, (int)n.Level, n.Index)).SequenceEqual([("Base", 0, 0), ("data", 1, 1), ("data", 2, 2), ("size", 3, 3)])).IsTrue();
			await Assert.That(nodes[1].MetaFlag).IsEqualTo(Inherited | TransferMetaFlags.AlignBytes);
			await Assert.That(nodes[2].MetaFlag).IsEqualTo(Inherited | TransferMetaFlags.DontAnimate)
				.Because("alignment is stored on every node, so it is never inherited");
			await Assert.That(nodes[3].MetaFlag).IsEqualTo(Inherited | TransferMetaFlags.DontAnimate)
				.Because("inherited flags accumulate across nested subtree references");
		}
	}

	[Test]
	public async Task SharedSubtreeNodesKeepTheirOwnFlagsInBlobVersionThirtyThree()
	{
		List<TypeTreeNode> nodes = ExpandNestedSubtrees(33);
		using (Assert.Multiple())
		{
			await Assert.That(nodes[2].MetaFlag).IsEqualTo(TransferMetaFlags.DontAnimate);
			await Assert.That(nodes[3].MetaFlag).IsEqualTo(TransferMetaFlags.NoTransferFlags);
		}
	}

	[Test]
	public async Task InheritedFlagsAreNotWrittenToTheStoredNodes()
	{
		SerializedFile file = BuildNestedSubtreeFile(35);
		byte[] written = Write(file);
		SerializedFile read = Read(written);
		read.Types[0].OldType.GetExpandedNodes();
		using (Assert.Multiple())
		{
			await Assert.That(read.SharedSubtrees.ToArray().All(tree => tree.Nodes.Skip(1).All(n => (n.MetaFlag & TransferMetaFlags.HideInEditor) == 0))).IsTrue();
			await Assert.That(Write(read).SequenceEqual(written)).IsTrue();
		}
	}

	private static List<TypeTreeNode> ExpandNestedSubtrees(uint blobVersion)
	{
		SerializedFile read = Read(Write(BuildNestedSubtreeFile(blobVersion)));
		return read.Types[0].OldType.GetExpandedNodes();
	}

	/// <summary>
	/// A type whose field references a shared subtree, which itself references a second shared subtree.
	/// </summary>
	/// <remarks>
	/// The type and name offsets point into the common string table: 0x80000000 "AABB", 0x80000037 "Base",
	/// 0x8000006A "data", 0x800000AC "GameObject", 0x800000DE "int" and 0x8000031B "size".
	/// </remarks>
	private static SerializedFile BuildNestedSubtreeFile(uint blobVersion)
	{
		FormatVersion generation = blobVersion >= 35 ? FormatVersion.DataComponentTablesRevision : FormatVersion.SharedSubtreeSupport;
		SerializedFileBuilder builder = CreateBuilder(generation, true);

		TypeTree inner = CreateTree(blobVersion, new(9, 9, 9, 9));
		inner.Nodes.Add(Node("AABB", "Base", 0, 0x80000000, 0x80000037));
		inner.Nodes.Add(Node("int", "size", 1, 0x800000DE, 0x8000031B, 1));

		TypeTree outer = CreateTree(blobVersion, new(4, 3, 2, 1));
		outer.SubtreeHashes = [inner.ContentHash];
		outer.Nodes.Add(Node("AABB", "Base", 0, 0x80000000, 0x80000037));
		outer.Nodes.Add(Node("AABB", "data", 1, 0x80000000, 0x8000006A, 1, SharedSubtreeReference, TransferMetaFlags.DontAnimate));
		builder.SharedSubtrees.Add(outer);
		builder.SharedSubtrees.Add(inner);

		SerializedType type = CreateType(blobVersion);
		type.OldType.SubtreeHashes = [outer.ContentHash];
		type.OldType.Nodes.Add(Node("GameObject", "Base", 0, 0x800000AC, 0x80000037));
		type.OldType.Nodes.Add(Node("AABB", "data", 1, 0x80000000, 0x8000006A, 1, SharedSubtreeReference,
			TransferMetaFlags.HideInEditor | TransferMetaFlags.TransferUsingFlowMappingStyle | TransferMetaFlags.AlignBytes));
		builder.Types.Add(type);
		return builder.Build();
	}

	private static SerializedFileBuilder CreateBuilder(FormatVersion generation, bool hasTypeTree)
	{
		SerializedFileBuilder builder = new();
		builder.Generation = generation;
		builder.HasTypeTree = hasTypeTree;
		return builder;
	}

	private static SerializedType CreateType(uint blobVersion)
	{
		SerializedType type = new();
		type.TypeID = 1;
		type.ScriptTypeIndex = -1;
		type.OldType.BlobVersion = blobVersion;
		return type;
	}

	private static TypeTree CreateTree(uint blobVersion, SerializedTypeBase.Hash128 contentHash)
	{
		TypeTree tree = new();
		tree.BlobVersion = blobVersion;
		tree.ContentHash = contentHash;
		return tree;
	}

	/// <summary>
	/// A node whose type and name are offsets into the common string table.
	/// </summary>
	private static TypeTreeNode Node(string type, string name, int level, uint typeOffset, uint nameOffset, int index = 0, int typeFlags = 0, TransferMetaFlags metaFlags = TransferMetaFlags.NoTransferFlags)
	{
		TypeTreeNode node = new(type, name, level, 0, index, 0, typeFlags, metaFlags);
		node.TypeStrOffset = typeOffset;
		node.NameStrOffset = nameOffset;
		return node;
	}

	private static SerializedFile Read(byte[] file)
	{
		using SmartStream stream = SmartStream.CreateMemory(file);
		return SerializedFileScheme.Default.Read(stream, "", "");
	}

	private static byte[] Write(SerializedFile file)
	{
		using SmartStream stream = SmartStream.CreateMemory();
		file.Write(stream);
		return stream.ToArray();
	}

	/// <summary>
	/// Builds a player file without type trees that holds one TextAsset object.
	/// </summary>
	/// <param name="metadataTail">The bytes after the shared subtree table, including the UserInformation string.</param>
	private static byte[] BuildFile(FormatVersion generation, ReadOnlySpan<byte> metadataTail)
	{
		using MemoryStream metadataStream = new();
		using (BinaryWriter metadata = new(metadataStream, Encoding.UTF8, true))
		{
			metadata.Write("7000.0.0a23\0"u8);
			metadata.Write(StandaloneWin64Player);
			metadata.Write(false); // No type trees.
			metadata.Write(1); // One type.
			metadata.Write(49); // TextAsset.
			metadata.Write(false); // Not stripped.
			metadata.Write((short)-1); // No script.
			metadata.Write(new byte[16]); // The type hash.
			metadata.Write(1); // One object. Its entry is 4-byte aligned: the metadata starts at 0x30 and 48 bytes precede it.
			metadata.Write(1L); // Path ID.
			metadata.Write(0L); // Offset in the data section.
			metadata.Write(ObjectData.Length);
			metadata.Write(0); // Type index.
			metadata.Write(0); // Script types.
			metadata.Write(0); // Externals.
			metadata.Write(0); // Reference types.
			metadata.Write(0); // Shared subtrees.
			metadata.Write(metadataTail);
		}
		byte[] metadataBytes = metadataStream.ToArray();

		const int HeaderSize = 0x30;
		int dataOffset = Align(HeaderSize + metadataBytes.Length, 16);
		int fileSize = Align(dataOffset + ObjectData.Length, 8);
		byte[] file = new byte[fileSize];
		BinaryPrimitives.WriteInt32BigEndian(file.AsSpan(0x08), (int)generation);
		BinaryPrimitives.WriteInt64BigEndian(file.AsSpan(0x10), metadataBytes.Length);
		BinaryPrimitives.WriteInt64BigEndian(file.AsSpan(0x18), fileSize);
		BinaryPrimitives.WriteInt64BigEndian(file.AsSpan(0x20), dataOffset);
		file[0x28] = 0; // Little endian.
		metadataBytes.CopyTo(file, HeaderSize);
		ObjectData.CopyTo(file, dataOffset);
		return file;
	}

	private static int Align(int value, int alignment)
	{
		return (value + alignment - 1) / alignment * alignment;
	}
}
