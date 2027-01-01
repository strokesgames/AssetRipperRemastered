using AssetRipper.Assets.Collections;
using AssetRipper.Export.Configuration;
using AssetRipper.Export.Tests.Unity7;
using AssetRipper.Export.UnityProjects;
using AssetRipper.Import.AssetCreation;
using AssetRipper.Import.Skipping;
using AssetRipper.Import.Structure.Assembly.Managers;
using AssetRipper.IO.Files;
using AssetRipper.IO.Files.SerializedFiles.Parser;
using AssetRipper.Primitives;
using AssetRipper.Processing;
using AssetRipper.SourceGenerated.Classes.ClassID_43;
using AssetRipper.SourceGenerated.Classes.ClassID_49;
using AssetRipper.SourceGenerated.Extensions;
using System.IO.Compression;

namespace AssetRipper.Export.Tests.Skipping;

/// <summary>
/// A damaged file or asset does not keep the rest of the game from being loaded.
/// </summary>
internal class DamagedFileTests
{
	[Test]
	public async Task SecondAssetWithTheSamePathIDIsSkipped()
	{
		VirtualFileSystem fileSystem = SyntheticGame.CreatePlayer();
		SyntheticGame.AddFile(fileSystem, "level0", SyntheticGame.CreateTextFile(["First", "Second", "Third"], null, objects => SetPathID(objects, 1, 1)));

		GameData gameData = Load(fileSystem);

		using (Assert.Multiple())
		{
			await Assert.That(GetTextAssets(gameData)).IsEqualTo("First Third");
			await Assert.That(GetSkipped(gameData)).IsEqualTo("TextAsset (path ID 1) in 'level0' could not be loaded: Another asset of the file has the same path ID."
				+ " It is not exported. The first asset with the same path ID is kept.");
		}
	}

	[Test]
	public async Task AssetWithoutAPathIDIsSkipped()
	{
		VirtualFileSystem fileSystem = SyntheticGame.CreatePlayer();
		SyntheticGame.AddFile(fileSystem, "level0", SyntheticGame.CreateTextFile(["First", "Second"], null, objects => SetPathID(objects, 0, 0)));

		GameData gameData = Load(fileSystem);

		using (Assert.Multiple())
		{
			await Assert.That(GetTextAssets(gameData)).IsEqualTo("Second");
			await Assert.That(SkipReport.ForLoading(gameData.GameBundle).Count).IsEqualTo(1);
		}
	}

	[Test]
	public async Task AssetWithTruncatedDataIsReportedAndTheOthersAreRead()
	{
		VirtualFileSystem fileSystem = SyntheticGame.CreatePlayer();
		SyntheticGame.AddFile(fileSystem, "level0", SyntheticGame.CreateTextFile(["First", "Second"], null, objects =>
		{
			ObjectInfo info = objects[0];
			info.ObjectData = info.ObjectData[..6];
			objects[0] = info;
		}));

		GameData gameData = Load(fileSystem);

		SkippedItem[] skipped = SkipReport.ForLoading(gameData.GameBundle).GetItems();
		using (Assert.Multiple())
		{
			await Assert.That(GetTextAssets(gameData)).IsEqualTo("Second");
			await Assert.That(gameData.GameBundle.FetchAssets().OfType<UnreadableObject>()).Count().IsEqualTo(1);
			await Assert.That(skipped).Count().IsEqualTo(1);
			await Assert.That(skipped[0].Name).IsEqualTo("TextAsset (path ID 1)");
			await Assert.That(skipped[0].File).IsEqualTo("level0");
		}
	}

	/// <summary>
	/// The file is loaded a second time as a dependency of the other one, which used to end the load.
	/// </summary>
	[Test]
	public async Task DamagedFileThatAnotherFileDependsOnIsReportedOnce()
	{
		using GameOnDisk game = new(nameof(DamagedFileThatAnotherFileDependsOnIsReportedOnce));
		game.AddFile("Game.exe", [0]);
		game.AddFile("Game_Data/level0", SyntheticGame.CreateTextFile(["Intact"], "sharedassets0.assets"));
		game.AddFile("Game_Data/sharedassets0.assets", CreateFileWithADamagedHeader());

		GameData gameData = Load(LocalFileSystem.Instance, game.Root);

		SkippedItem[] skipped = SkipReport.ForLoading(gameData.GameBundle).GetItems();
		using (Assert.Multiple())
		{
			await Assert.That(GetTextAssets(gameData)).IsEqualTo("Intact");
			await Assert.That(skipped).Count().IsEqualTo(1);
			await Assert.That(skipped[0].Name).IsEqualTo("File 'sharedassets0.assets'");
		}
	}

	/// <summary>
	/// Such a file is not recognized as one with assets, so its assets used to be missing without a word.
	/// </summary>
	[Test]
	public async Task FileThatIsCutOffIsReported()
	{
		VirtualFileSystem fileSystem = SyntheticGame.CreatePlayer();
		SyntheticGame.AddFile(fileSystem, "level0", SyntheticGame.CreateTextFile(["Intact"], "sharedassets0.assets"));
		SyntheticGame.AddFile(fileSystem, "sharedassets0.assets", SyntheticGame.CreateTextFile(["Lost"])[..^20]);
		SyntheticGame.AddFile(fileSystem, "sharedassets0.assets.resS", [1, 2, 3, 4]);

		GameData gameData = Load(fileSystem);

		using (Assert.Multiple())
		{
			await Assert.That(GetTextAssets(gameData)).IsEqualTo("Intact");
			await Assert.That(GetSkipped(gameData)).IsEqualTo("File 'sharedassets0.assets' could not be loaded: It is cut off, damaged or encrypted. All its assets are missing.");
		}
	}

	/// <summary>
	/// The Unity version of an Android game is read from this file before anything is loaded.
	/// </summary>
	[Test]
	public async Task DamagedGlobalGameManagersDoNotEndTheLoad()
	{
		using GameOnDisk game = new(nameof(DamagedGlobalGameManagersDoNotEndTheLoad));
		game.AddFile("META-INF/MANIFEST.MF", []);
		game.AddFile("assets/bin/Data/level0", SyntheticGame.CreateTextFile(["Intact"]));
		game.AddFile("assets/bin/Data/globalgamemanagers", CreateFileWithADamagedHeader());

		GameData gameData = Load(LocalFileSystem.Instance, game.Root);

		using (Assert.Multiple())
		{
			await Assert.That(gameData.PlatformStructure!.GetType().Name).IsEqualTo("AndroidGameStructure");
			await Assert.That(GetTextAssets(gameData)).IsEqualTo("Intact");
			await Assert.That(GetSkipped(gameData)).StartsWith("File 'globalgamemanagers' could not be loaded");
		}
	}

	/// <summary>
	/// Only the extracted files are checked, because a <see cref="VirtualFileSystem"/> reads a file from where writing it ended.
	/// </summary>
	[Test]
	public async Task DamagedFileInAnArchiveIsSkippedAndTheOthersAreExtracted()
	{
		VirtualFileSystem fileSystem = new();
		fileSystem.Directory.Create("/files");
		CoreClrTestPlayer.WriteFile(fileSystem, "/files/game.zip", CreateArchiveWithADamagedEntry());

		GameData gameData = Load(fileSystem, "/files/game.zip");

		string[] extracted = fileSystem.Directory.GetFiles(fileSystem.TemporaryDirectory, "*", SearchOption.AllDirectories);
		using (Assert.Multiple())
		{
			await Assert.That(string.Join(' ', extracted.Select(path => Path.GetFileName(path)))).IsEqualTo("level0");
			await Assert.That(fileSystem.File.ReadAllBytes(extracted[0])).IsEquivalentTo(SyntheticGame.CreateTextFile(["Intact"]));
			await Assert.That(GetSkipped(gameData)).Contains("level1 in '/files/game.zip' could not be extracted");
		}
	}

	/// <summary>
	/// The list of the files is at the end of an archive. The name of the second file in it is longer than the rest of the archive.
	/// </summary>
	[Test]
	public async Task FilesBeforeTheDamagedPlaceInTheListOfAnArchiveAreExtracted()
	{
		using MemoryStream stream = new();
		using (ZipArchive archive = new(stream, ZipArchiveMode.Create, true))
		{
			WriteEntry(archive, "level0", SyntheticGame.CreateTextFile(["Intact"]));
			WriteEntry(archive, "damaged", [1, 2, 3]);
		}
		byte[] bytes = stream.ToArray();
		const int OffsetOfNameLength = 28;
		bytes.AsSpan(bytes.AsSpan().LastIndexOf("PK\x01\x02"u8) + OffsetOfNameLength, sizeof(ushort)).Fill(0xFF);
		VirtualFileSystem fileSystem = new();
		fileSystem.Directory.Create("/files");
		CoreClrTestPlayer.WriteFile(fileSystem, "/files/game.zip", bytes);

		GameData gameData = Load(fileSystem, "/files/game.zip");

		string[] extracted = fileSystem.Directory.GetFiles(fileSystem.TemporaryDirectory, "*", SearchOption.AllDirectories);
		using (Assert.Multiple())
		{
			await Assert.That(fileSystem.File.ReadAllBytes(extracted.Single(path => Path.GetFileName(path) == "level0"))).IsEquivalentTo(SyntheticGame.CreateTextFile(["Intact"]));
			await Assert.That(GetSkipped(gameData)).Contains("/files/game.zip could not be listed completely: ").And.Contains("The files after the damaged place are not loaded.");
		}
	}

	/// <summary>
	/// Not every folder can be read, for example when it belongs to another account of the computer.
	/// </summary>
	[Test]
	public async Task FolderThatCannotBeSearchedDoesNotKeepTheOthersFromBeingSearched()
	{
		using GameOnDisk game = new(nameof(FolderThatCannotBeSearchedDoesNotKeepTheOthersFromBeingSearched));
		game.AddFile("a/level0", SyntheticGame.CreateTextFile(["First"]));
		game.AddFile("closed/level1", SyntheticGame.CreateTextFile(["Lost"]));
		game.AddFile("z/level2", SyntheticGame.CreateTextFile(["Second"]));
		FailingFileSystem fileSystem = new(LocalFileSystem.Instance, search: path => ThrowIfNamed(path, "closed"));

		GameData gameData = Load(fileSystem, game.Root);

		using (Assert.Multiple())
		{
			await Assert.That(GetTextAssets(gameData)).IsEqualTo("First Second");
			await Assert.That(SkipReport.ForLoading(gameData.GameBundle).GetItems().Single().ToString())
				.Contains("closed could not be searched for game files: Simulated lock. Files in it that belong to the game are missing.");
		}
	}

	/// <summary>
	/// A running game or another program can lock a file. It is opened several times to find out what it is, but it is one problem.
	/// </summary>
	[Test]
	public async Task FileThatCannotBeOpenedIsReportedOnceAndTheOthersAreLoaded()
	{
		using GameOnDisk game = new(nameof(FileThatCannotBeOpenedIsReportedOnceAndTheOthersAreLoaded));
		game.AddFile("files/level0", SyntheticGame.CreateTextFile(["First"]));
		game.AddFile("files/locked", SyntheticGame.CreateTextFile(["Lost"]));
		game.AddFile("files/z", SyntheticGame.CreateTextFile(["Second"]));
		FailingFileSystem fileSystem = new(LocalFileSystem.Instance, openRead: (path, stream) =>
		{
			if (Path.GetFileName(path) == "locked")
			{
				stream.Dispose();
				ThrowIfNamed(path, "locked");
			}
			return stream;
		});

		GameData gameData = Load(fileSystem, game.Root);

		using (Assert.Multiple())
		{
			await Assert.That(GetTextAssets(gameData)).IsEqualTo("First Second");
			await Assert.That(SkipReport.ForLoading(gameData.GameBundle).GetItems().Single().ToString())
				.Contains("locked could not be opened: Simulated lock. If it belongs to the game, its content is missing.");
		}
	}

	/// <summary>
	/// The mesh states more vertices than it has. Its vertices have to be converted, because their format changed in 2018.2.
	/// </summary>
	[Test]
	public async Task AssetThatCannotBeConvertedToTheTargetVersionIsTakenOut()
	{
		VirtualFileSystem fileSystem = SyntheticGame.CreatePlayer();
		SyntheticGame.AddFile(fileSystem, "level0", SyntheticGame.CreateFile(collection =>
		{
			IMesh mesh = collection.CreateMesh();
			mesh.Name = "Damaged";
			mesh.VertexData.Channels!.AddNew().Dimension = 3;
			mesh.VertexData.VertexCount = 1000;
			mesh.VertexData.Data = new byte[12];
			ITextAsset text = collection.CreateTextAsset();
			text.Name = "Intact";
			text.Script_C49 = "content";
		}));
		FullConfiguration settings = new();
		settings.ImportSettings.TargetVersion = new UnityVersion(2017, 4, 0, UnityVersionType.Final, 1);

		GameData gameData = new ExportHandler(settings).LoadAndProcess([CoreClrTestPlayer.Root], fileSystem);

		using (Assert.Multiple())
		{
			await Assert.That(gameData.GameBundle.FetchAssets().OfType<SkippedObject>().Single().Name.String).IsEqualTo("Damaged");
			await Assert.That(GetTextAssets(gameData)).IsEqualTo("Intact");
			await Assert.That(GetSkipped(gameData)).StartsWith("Mesh 'Damaged' (path ID 1) in 'level0' could not be converted to the target version: There is not enough data for 1000 vertices.");
		}
	}

	[Test]
	public async Task ArchiveThatCannotBeOpenedFailsWithItsNameAndReason()
	{
		VirtualFileSystem fileSystem = new();
		fileSystem.Directory.Create("/files");
		CoreClrTestPlayer.WriteFile(fileSystem, "/files/game.zip", CreateArchiveWithADamagedEntry()[..60]);

		ArgumentException? exception = await Assert.That(() => Load(fileSystem, "/files/game.zip")).Throws<ArgumentException>();

		await Assert.That(exception!.Message).StartsWith("/files/game.zip could not be extracted");
	}

	/// <param name="cutOff">Whether the file ends in its header. Otherwise its metadata is damaged.</param>
	[Test]
	[Arguments(false)]
	[Arguments(true)]
	public async Task DamagedAssemblyDoesNotTakeTheScriptsOfTheOthers(bool cutOff)
	{
		byte[] damaged = CoreClrTestPlayer.EmptyAssembly("Damaged");
		VirtualFileSystem fileSystem = CoreClrTestPlayer.CreateMonoPlayer();
		CoreClrTestPlayer.WriteFile(fileSystem, $"{CoreClrTestPlayer.DataManagedFolder}/Assembly-CSharp.dll", CoreClrTestPlayer.GameAssembly());
		CoreClrTestPlayer.WriteFile(fileSystem, $"{CoreClrTestPlayer.DataManagedFolder}/Damaged.dll", cutOff ? damaged[..40] : DamageMetadata(damaged));
		SyntheticGame.AddFile(fileSystem, "level0", SyntheticGame.CreateTextFile(["Intact"]));

		GameData gameData = Load(fileSystem);

		string[] assemblies = gameData.AssemblyManager.GetAssemblies().Select(assembly => assembly.Name!.ToString()).Where(name => !name.StartsWith("System", StringComparison.Ordinal)).Order(StringComparer.Ordinal).ToArray();
		using (Assert.Multiple())
		{
			await Assert.That(gameData.AssemblyManager.ScriptingBackend).IsEqualTo(Import.Structure.Assembly.ScriptingBackend.Mono);
			await Assert.That(string.Join(' ', assemblies)).IsEqualTo("Assembly-CSharp mscorlib");
			await Assert.That(GetSkipped(gameData)).StartsWith("Assembly 'Damaged' could not be loaded");
		}
	}

	[Test]
	public async Task IntactGameIsLoadedWithoutSkippingAnything()
	{
		VirtualFileSystem fileSystem = SyntheticGame.CreatePlayer();
		SyntheticGame.AddFile(fileSystem, "level0", SyntheticGame.CreateTextFile(["First", "Second"], "sharedassets0.assets"));
		SyntheticGame.AddFile(fileSystem, "sharedassets0.assets", SyntheticGame.CreateTextFile(["Third"]));

		GameData gameData = Load(fileSystem);

		using (Assert.Multiple())
		{
			await Assert.That(GetTextAssets(gameData)).IsEqualTo("First Second Third");
			await Assert.That(GetSkipped(gameData)).IsEqualTo("");
		}
	}

	private static GameData Load(FileSystem fileSystem, string path = CoreClrTestPlayer.Root)
	{
		return new ExportHandler(new FullConfiguration()).LoadAndProcess([path], fileSystem);
	}

	/// <summary>
	/// The names of the text assets. The ones that come from the engine have no name.
	/// </summary>
	private static string GetTextAssets(GameData gameData)
	{
		return string.Join(' ', gameData.GameBundle.FetchAssets().OfType<ITextAsset>().Select(asset => asset.Name.String).Where(name => name.Length > 0).Order(StringComparer.Ordinal));
	}

	private static string GetSkipped(GameData gameData)
	{
		return string.Join('|', SkipReport.ForLoading(gameData.GameBundle).GetItems().Select(item => item.ToString()));
	}

	private static void ThrowIfNamed(string path, string name)
	{
		if (Path.GetFileName(path) == name)
		{
			throw new UnauthorizedAccessException("Simulated lock.");
		}
	}

	private static void SetPathID(List<ObjectInfo> objects, int index, long pathID)
	{
		ObjectInfo info = objects[index];
		info.FileID = pathID;
		objects[index] = info;
	}

	/// <summary>
	/// The header is intact, so the file is recognized, but an object has a type that does not exist.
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

	/// <summary>
	/// An archive with the intact file level0 and the file level1, whose compressed data is overwritten.
	/// </summary>
	private static byte[] CreateArchiveWithADamagedEntry()
	{
		byte[] damaged = SyntheticGame.CreateTextFile(["Damaged"]);
		using MemoryStream stream = new();
		using (ZipArchive archive = new(stream, ZipArchiveMode.Create, true))
		{
			WriteEntry(archive, "level0", SyntheticGame.CreateTextFile(["Intact"]));
			WriteEntry(archive, "level1", damaged);
		}
		byte[] bytes = stream.ToArray();
		int nameOfSecondEntry = bytes.AsSpan().IndexOf("level1"u8);
		// A deflate block of the reserved type 3 cannot be decompressed.
		bytes.AsSpan(nameOfSecondEntry + "level1".Length, 20).Fill(0xFF);
		return bytes;
	}

	private static void WriteEntry(ZipArchive archive, string name, byte[] contents)
	{
		using Stream entry = archive.CreateEntry(name, CompressionLevel.Optimal).Open();
		entry.Write(contents);
	}

	/// <summary>
	/// Overwrites the signature of the metadata, so the file is still a .NET assembly according to its header.
	/// </summary>
	private static byte[] DamageMetadata(byte[] assembly)
	{
		assembly.AsSpan(assembly.AsSpan().IndexOf("BSJB"u8), 4).Clear();
		return assembly;
	}
}
