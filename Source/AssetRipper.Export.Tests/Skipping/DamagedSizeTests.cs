using AssetRipper.Export.Configuration;
using AssetRipper.Export.UnityProjects;
using AssetRipper.Import.AssetCreation;
using AssetRipper.Import.Skipping;
using AssetRipper.IO.Endian;
using AssetRipper.IO.Files;
using AssetRipper.IO.Files.ResourceFiles;
using AssetRipper.IO.Files.SerializedFiles;
using AssetRipper.IO.Files.SerializedFiles.Parser;
using AssetRipper.IO.Files.SerializedFiles.Parser.TypeTrees;
using AssetRipper.IO.Files.Streams.Smart;
using AssetRipper.IO.Files.WebFiles;
using AssetRipper.Processing;
using AssetRipper.SourceGenerated;
using AssetRipper.SourceGenerated.Classes.ClassID_49;
using System.Buffers.Binary;

namespace AssetRipper.Export.Tests.Skipping;

/// <summary>
/// A damaged count or size is larger than the file that states it. Asking for that much memory used to look like a computer
/// without free memory, which has to end the load.
/// </summary>
internal class DamagedSizeTests
{
	private const int SizeOfTypeEntry = 23;

	/// <summary>
	/// The file is loaded a second time as a dependency of the other one.
	/// </summary>
	/// <param name="ofTypes">Whether the number of types is damaged. Otherwise it is the number of objects.</param>
	[Test]
	[Arguments(true)]
	[Arguments(false)]
	public async Task ImpossibleCountInADependencyDoesNotEndTheLoad(bool ofTypes)
	{
		using GameOnDisk game = new($"{nameof(ImpossibleCountInADependencyDoesNotEndTheLoad)}{ofTypes}");
		game.AddFile("Game.exe", [0]);
		game.AddFile("Game_Data/level0", SyntheticGame.CreateTextFile(["Intact"], "sharedassets0.assets"));
		game.AddFile("Game_Data/sharedassets0.assets", CreateFileWithAnImpossibleCount(ofTypes));

		GameData gameData = Load(game);

		using (Assert.Multiple())
		{
			await Assert.That(GetTextAssets(gameData)).IsEqualTo("Intact");
			await Assert.That(GetSkippedNames(gameData)).IsEqualTo("File 'sharedassets0.assets'");
		}
	}

	[Test]
	public async Task ImpossibleCountInTheDataBundleDoesNotTakeTheRestOfTheGame()
	{
		using GameOnDisk game = new(nameof(ImpossibleCountInTheDataBundleDoesNotTakeTheRestOfTheGame));
		game.AddFile("META-INF/MANIFEST.MF", []);
		game.AddFile("assets/bin/Data/data.unity3d", SyntheticBundle.CreateCompressed(1000, -1,
			("level0", SyntheticGame.CreateTextFile(["Intact"])),
			("sharedassets0.assets", CreateFileWithAnImpossibleCount(false)),
			("level1", SyntheticGame.CreateTextFile(["Also intact"]))));

		GameData gameData = Load(game);

		using (Assert.Multiple())
		{
			await Assert.That(GetTextAssets(gameData)).IsEqualTo("Also intact|Intact");
			await Assert.That(GetSkippedNames(gameData)).IsEqualTo("File 'sharedassets0.assets'");
		}
	}

	/// <summary>
	/// The size belongs to one asset, so the others in the file can still be read.
	/// </summary>
	/// <param name="size">The damaged size.</param>
	/// <param name="name">How the asset is reported. Its name is known if there is any data.</param>
	[Test]
	[Arguments(int.MaxValue, "TextAsset 'First' (path ID 1)")]
	[Arguments(-1, "TextAsset (path ID 1)")]
	public async Task AssetWithAnImpossibleSizeIsTheOnlyOneThatIsLost(int size, string name)
	{
		byte[] file = SyntheticGame.CreateTextFile(["First", "Second"]);
		int firstObject = (GetOffsetOfObjectCount(file) + sizeof(int) + 3) & ~3;
		int offsetOfSize = firstObject + sizeof(long) + sizeof(long);
		BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(offsetOfSize), size);
		using GameOnDisk game = new($"{nameof(AssetWithAnImpossibleSizeIsTheOnlyOneThatIsLost)}{size}");
		game.AddFile("Game.exe", [0]);
		game.AddFile("Game_Data/level0", file);

		GameData gameData = Load(game);

		using (Assert.Multiple())
		{
			await Assert.That(GetTextAssets(gameData)).IsEqualTo("Second");
			await Assert.That(gameData.GameBundle.FetchAssets().OfType<UnreadableObject>()).Count().IsEqualTo(1);
			await Assert.That(GetSkippedNames(gameData)).IsEqualTo(name);
		}
	}

	/// <summary>
	/// The type tree is in front of everything else in the file, so nothing after it can be read.
	/// </summary>
	/// <param name="ofNodes">Whether the number of nodes is damaged. Otherwise it is the size of their names.</param>
	[Test]
	[Arguments(true)]
	[Arguments(false)]
	public async Task ImpossibleSizeOfATypeTreeIsDamageAndNotALackOfMemory(bool ofNodes)
	{
		SerializedType type = new();
		type.TypeID = (int)ClassIDType.TextAsset;
		type.ScriptTypeIndex = -1;
		TypeTreeNode node = new("int", "Base", 0, false);
		// These names are in the engine's own list, so the file does not contain them.
		node.TypeStrOffset = 0x800000DE;
		node.NameStrOffset = 0x80000037;
		type.OldType.Nodes.Add(node);
		SerializedFileBuilder builder = new();
		builder.Generation = FormatVersion.LargeFilesSupport;
		builder.Version = SyntheticGame.Version;
		builder.EndianType = EndianType.LittleEndian;
		builder.HasTypeTree = true;
		builder.Types.Add(type);
		using MemoryStream stream = new();
		builder.Build().Write(stream);
		byte[] file = stream.ToArray();
		int offsetOfNodeCount = CheckCount(file, GetOffsetOfTypeCount(file) + sizeof(int) + SizeOfTypeEntry, 1);
		await Assert.That(() => SchemeReader.ReadFile(file, "level0", "level0")).IsTypeOf<SerializedFile>();

		BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(ofNodes ? offsetOfNodeCount : offsetOfNodeCount + sizeof(int)), int.MaxValue);

		await Assert.That(() => SchemeReader.ReadFile(file, "level0", "level0")).Throws<InvalidDataException>();
	}

	[Test]
	public async Task WebFileKeepsTheFilesBesideOneWithAnImpossibleSize()
	{
		WebFile file = new();
		file.AddResourceFile(new ResourceFile(new byte[50], "game.data", "first"));
		file.AddResourceFile(new ResourceFile(new byte[50], "game.data", "second"));
		using SmartStream stream = SmartStream.CreateMemory();
		file.Write(stream);
		stream.Position = 0;
		byte[] bytes = new byte[stream.Length];
		stream.ReadExactly(bytes);
		// The size is followed by the length of the name and the name.
		Span<byte> size = bytes.AsSpan(bytes.AsSpan().IndexOf("second"u8) - 2 * sizeof(int));
		bool found = BinaryPrimitives.ReadInt32LittleEndian(size) == 50;
		BinaryPrimitives.WriteInt32LittleEndian(size, int.MaxValue);

		await Assert.That(found).IsTrue();
		await AssertOnlyTheSecondIsLost(bytes);
	}

	[Test]
	public async Task RawBundleKeepsTheFilesBesideOneWithAnImpossibleSize()
	{
		byte[] bytes = SyntheticBundle.CreateRaw(("first", new byte[50]), ("second", new byte[50]));
		// The name ends with a zero and is followed by the offset and the size.
		Span<byte> size = bytes.AsSpan(bytes.AsSpan().IndexOf("second"u8) + "second".Length + 1 + sizeof(int));
		bool found = BinaryPrimitives.ReadInt32BigEndian(size) == 50;
		BinaryPrimitives.WriteInt32BigEndian(size, int.MaxValue);

		await Assert.That(found).IsTrue();
		await AssertOnlyTheSecondIsLost(bytes);
	}

	private static async Task AssertOnlyTheSecondIsLost(byte[] bytes)
	{
		FileContainer container = (FileContainer)SchemeReader.ReadFile(bytes, "game.data", "game.data");
		container.ReadContentsRecursively();
		using (Assert.Multiple())
		{
			await Assert.That(string.Join(' ', container.ResourceFiles.Select(file => file.Name))).IsEqualTo("first");
			await Assert.That(string.Join(' ', container.FailedFiles.Select(file => file.Name))).IsEqualTo("second");
		}
	}

	private static GameData Load(GameOnDisk game)
	{
		return new ExportHandler(new FullConfiguration()).LoadAndProcess([game.Root], LocalFileSystem.Instance);
	}

	private static string GetTextAssets(GameData gameData)
	{
		return string.Join('|', gameData.GameBundle.FetchAssets().OfType<ITextAsset>().Select(asset => asset.Name.String).Where(name => name.Length > 0).Order(StringComparer.Ordinal));
	}

	private static string GetSkippedNames(GameData gameData)
	{
		return string.Join('|', SkipReport.ForLoading(gameData.GameBundle).GetItems().Select(item => item.Name));
	}

	private static byte[] CreateFileWithAnImpossibleCount(bool ofTypes)
	{
		byte[] file = SyntheticGame.CreateTextFile(["Lost"]);
		BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(ofTypes ? GetOffsetOfTypeCount(file) : GetOffsetOfObjectCount(file)), int.MaxValue);
		return file;
	}

	/// <summary>
	/// The number of types follows the version, the platform, and whether there are type trees.
	/// </summary>
	private static int GetOffsetOfTypeCount(byte[] file)
	{
		byte[] version = [.. System.Text.Encoding.ASCII.GetBytes(SyntheticGame.Version.ToString()), 0];
		int offset = file.AsSpan().IndexOf(version) + version.Length + sizeof(int) + sizeof(bool);
		return CheckCount(file, offset, 1);
	}

	/// <summary>
	/// The number of objects follows the only type.
	/// </summary>
	private static int GetOffsetOfObjectCount(byte[] file)
	{
		int offset = GetOffsetOfTypeCount(file) + sizeof(int) + SizeOfTypeEntry;
		return CheckCount(file, offset, null);
	}

	private static int CheckCount(byte[] file, int offset, int? expected)
	{
		int count = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(offset));
		if (count is < 1 or > 2 || (expected is not null && count != expected))
		{
			throw new InvalidOperationException($"There is no count at {offset}, but {count}.");
		}
		return offset;
	}
}
