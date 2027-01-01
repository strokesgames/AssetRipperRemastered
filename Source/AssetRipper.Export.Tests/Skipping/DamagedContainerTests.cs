using AssetRipper.Export.Configuration;
using AssetRipper.Export.UnityProjects;
using AssetRipper.Import.Skipping;
using AssetRipper.IO.Files;
using AssetRipper.IO.Files.ResourceFiles;
using AssetRipper.IO.Files.SerializedFiles.Parser;
using AssetRipper.IO.Files.Streams.Smart;
using AssetRipper.IO.Files.WebFiles;
using AssetRipper.Processing;
using AssetRipper.SourceGenerated.Classes.ClassID_49;

namespace AssetRipper.Export.Tests.Skipping;

/// <summary>
/// A damaged file inside of an asset bundle or web file does not take the other files in it with it.
/// </summary>
internal class DamagedContainerTests
{
	/// <summary>
	/// An Android game has all its levels and assets in this one bundle, so the whole game used to be lost.
	/// </summary>
	[Test]
	public async Task DamagedFileInTheDataBundleDoesNotTakeTheRestOfTheGame()
	{
		using GameOnDisk game = new(nameof(DamagedFileInTheDataBundleDoesNotTakeTheRestOfTheGame));
		game.AddFile("META-INF/MANIFEST.MF", []);
		game.AddFile("assets/bin/Data/data.unity3d", SyntheticBundle.CreateCompressed(1000, -1,
			("level0", SyntheticGame.CreateTextFile(["Intact"])),
			("sharedassets0.assets", CreateFileWithADamagedHeader()),
			("level1", SyntheticGame.CreateTextFile(["Also intact"]))));

		GameData gameData = new ExportHandler(new FullConfiguration()).LoadAndProcess([game.Root], LocalFileSystem.Instance);

		SkippedItem[] skipped = SkipReport.ForLoading(gameData.GameBundle).GetItems();
		using (Assert.Multiple())
		{
			await Assert.That(string.Join('|', gameData.GameBundle.FetchAssets().OfType<ITextAsset>().Select(asset => asset.Name.String).Where(name => name.Length > 0).Order(StringComparer.Ordinal))).IsEqualTo("Also intact|Intact");
			await Assert.That(skipped).Count().IsEqualTo(1);
			await Assert.That(skipped[0].Name).IsEqualTo("File 'sharedassets0.assets'");
			await Assert.That(skipped[0].File).IsEqualTo("data.unity3d");
		}
	}

	/// <summary>
	/// All the files in a bundle have the path of the bundle, so only the first one of them used to be reported.
	/// </summary>
	[Test]
	public async Task EveryCutOffFileInABundleIsReported()
	{
		using GameOnDisk game = new(nameof(EveryCutOffFileInABundleIsReported));
		game.AddFile("META-INF/MANIFEST.MF", []);
		game.AddFile("assets/bin/Data/data.unity3d", SyntheticBundle.CreateCompressed(1000, -1,
			("level0", SyntheticGame.CreateTextFile(["Intact"])),
			("level1", SyntheticGame.CreateTextFile(["Lost"])[..^20]),
			("sharedassets1.assets", SyntheticGame.CreateTextFile(["Lost as well"])[..^20])));

		GameData gameData = new ExportHandler(new FullConfiguration()).LoadAndProcess([game.Root], LocalFileSystem.Instance);

		await Assert.That(string.Join('|', SkipReport.ForLoading(gameData.GameBundle).GetItems().Select(item => $"{item.Name} in {item.File}")))
			.IsEqualTo("File 'level1' in data.unity3d|File 'sharedassets1.assets' in data.unity3d");
	}

	/// <summary>
	/// A resS file holds the data of textures, so its loss means something else than that of a file with assets.
	/// </summary>
	[Test]
	public async Task DamagedDataFileIsDescribedAsSuch()
	{
		using GameOnDisk game = new(nameof(DamagedDataFileIsDescribedAsSuch));
		game.AddFile("META-INF/MANIFEST.MF", []);
		game.AddFile("assets/bin/Data/data.unity3d", SyntheticBundle.CreateCompressed(1000, 0,
			("level0.resS", CreateContents(1000, 1)),
			("level0", SyntheticGame.CreateTextFile(["Intact"]))));

		GameData gameData = new ExportHandler(new FullConfiguration()).LoadAndProcess([game.Root], LocalFileSystem.Instance);

		await Assert.That(SkipReport.ForLoading(gameData.GameBundle).GetItems().Single().ToString())
			.StartsWith("File 'level0.resS' in 'data.unity3d' could not be loaded: ").And.EndsWith(" The textures, meshes and sounds in it are missing.");
	}

	/// <summary>
	/// The second file starts in the block in which the first one ends. When the block could not be unpacked for the first file,
	/// the second one used to get whatever was in the memory for the block.
	/// </summary>
	[Test]
	public async Task BlockThatCannotBeUnpackedFailsForEveryFileInIt()
	{
		byte[] bundle = SyntheticBundle.CreateCompressed(100, 1,
			("first", CreateContents(150, 1)),
			("second", CreateContents(30, 2)),
			("third", CreateContents(120, 3)));

		FileContainer container = Read(bundle);

		using (Assert.Multiple())
		{
			await Assert.That(string.Join(' ', container.FailedFiles.Select(file => file.Name))).IsEqualTo("first second third");
			await Assert.That(container.ResourceFiles).IsEmpty();
		}
	}

	[Test]
	public async Task FilesOutsideOfADamagedBlockAreIntact()
	{
		byte[] bundle = SyntheticBundle.CreateCompressed(100, 1,
			("first", CreateContents(100, 1)),
			("second", CreateContents(100, 2)),
			("third", CreateContents(120, 3)));

		FileContainer container = Read(bundle);

		using (Assert.Multiple())
		{
			await Assert.That(string.Join(' ', container.FailedFiles.Select(file => file.Name))).IsEqualTo("second");
			await Assert.That(string.Join(' ', container.ResourceFiles.Select(file => file.Name))).IsEqualTo("first third");
			await Assert.That(container.ResourceFiles[1].ToByteArray()).IsEquivalentTo(CreateContents(120, 3));
		}
	}

	[Test]
	public async Task WebFileThatIsCutOffKeepsTheFilesBeforeTheCut()
	{
		WebFile file = new();
		file.AddResourceFile(new ResourceFile(CreateContents(50, 1), "game.data", "first"));
		file.AddResourceFile(new ResourceFile(CreateContents(50, 2), "game.data", "second"));
		using SmartStream stream = SmartStream.CreateMemory();
		file.Write(stream);
		stream.Position = 0;
		byte[] bytes = new byte[stream.Length];
		stream.ReadExactly(bytes);

		await AssertOnlyTheSecondIsLost(Read(bytes[..^20]));
	}

	[Test]
	public async Task RawBundleThatIsCutOffKeepsTheFilesBeforeTheCut()
	{
		byte[] bundle = SyntheticBundle.CreateRaw(("first", CreateContents(50, 1)), ("second", CreateContents(50, 2)));

		using (Assert.Multiple())
		{
			await Assert.That(Read(bundle).ResourceFiles).Count().IsEqualTo(2);
			await AssertOnlyTheSecondIsLost(Read(bundle[..^20]));
		}
	}

	private static async Task AssertOnlyTheSecondIsLost(FileContainer container)
	{
		using (Assert.Multiple())
		{
			await Assert.That(string.Join(' ', container.ResourceFiles.Select(file => file.Name))).IsEqualTo("first");
			await Assert.That(container.ResourceFiles[0].ToByteArray()).IsEquivalentTo(CreateContents(50, 1));
			await Assert.That(string.Join(' ', container.FailedFiles.Select(file => file.Name))).IsEqualTo("second");
		}
	}

	private static FileContainer Read(byte[] bytes)
	{
		FileContainer container = (FileContainer)SchemeReader.ReadFile(bytes, "game.data", "game.data");
		container.ReadContentsRecursively();
		return container;
	}

	private static byte[] CreateContents(int length, byte value)
	{
		byte[] result = new byte[length];
		result.AsSpan().Fill(value);
		return result;
	}

	/// <summary>
	/// The file is recognized, but an object has a type that does not exist.
	/// </summary>
	private static byte[] CreateFileWithADamagedHeader()
	{
		return SyntheticGame.CreateTextFile(["Lost"], null, objects =>
		{
			ObjectInfo info = objects[0];
			info.SerializedTypeIndex = 1000;
			objects[0] = info;
		});
	}
}
