using AssetRipper.Import.Platforms;
using AssetRipper.Import.Structure.Platforms;
using AssetRipper.IO.Files;
using TUnit.Assertions.Enums;

namespace AssetRipper.Export.Tests.AndroidImport;

/// <summary>
/// Platform detection and file collection for an unpacked APK with zero, one or two unpacked OBB files.
/// </summary>
internal class AndroidObbStructureTests
{
	private const string Apk = "/apk";
	private const string Main = "/main";
	private const string Patch = "/patch";
	private const string ApkData = "/apk/assets/bin/Data";
	private const string MainData = "/main/assets/bin/Data";
	private const string PatchData = "/patch/assets/bin/Data";
	private const byte MainMarker = 1;
	private const byte PatchMarker = 2;

	private static VirtualFileSystem CreateGame(bool main, bool patch)
	{
		VirtualFileSystem fileSystem = new();
		AndroidTestArchives.CreateApkFolder(fileSystem, Apk, "level0");
		if (main)
		{
			AndroidTestArchives.CreateObbFolder(fileSystem, Main, MainMarker, "level1", "level2", "sharedassets1.assets", "sharedassets1.assets.resS", "shared.resource");
		}
		if (patch)
		{
			AndroidTestArchives.CreateObbFolder(fileSystem, Patch, PatchMarker, "level1", "level3", "shared.resource");
		}
		return fileSystem;
	}

	private static (PlatformGameStructure? Platform, PlatformGameStructure? Mixed) Detect(VirtualFileSystem fileSystem, params string[] paths)
	{
		List<string> list = [.. paths];
		PlatformChecker.CheckPlatform(list, fileSystem, out PlatformGameStructure? platform, out MixedGameStructure? mixed);
		platform?.CollectFiles(true);
		return (platform, mixed);
	}

	private static string[] FilesNamed(PlatformGameStructure platform, string name)
	{
		return platform.Files.Where(pair => pair.Key == name).Select(pair => pair.Value).ToArray();
	}

	[Test]
	public async Task ApkAloneUsesOnlyTheApkData()
	{
		VirtualFileSystem fileSystem = CreateGame(main: false, patch: false);

		(PlatformGameStructure? platform, PlatformGameStructure? mixed) = Detect(fileSystem, Apk);
		using (Assert.Multiple())
		{
			await Assert.That(platform!.GetType().Name).IsEqualTo("AndroidGameStructure");
			await Assert.That(mixed).IsNull();
			await Assert.That(platform.DataPaths).IsEquivalentTo(new string[] { ApkData }, CollectionOrdering.Matching);
			await Assert.That(platform.Files.Select(pair => pair.Key)).IsEquivalentTo(new string[] { "level0" });
		}
	}

	[Test]
	public async Task ApkWithMainObbAddsTheObbData()
	{
		VirtualFileSystem fileSystem = CreateGame(main: true, patch: false);

		(PlatformGameStructure? platform, PlatformGameStructure? mixed) = Detect(fileSystem, Main, Apk);
		using (Assert.Multiple())
		{
			await Assert.That(platform!.GetType().Name).IsEqualTo("AndroidGameStructure");
			await Assert.That(mixed).IsNull();
			await Assert.That(platform.DataPaths).IsEquivalentTo(new string[] { ApkData, MainData }, CollectionOrdering.Matching);
			await Assert.That(FilesNamed(platform, "level1")).IsEquivalentTo(new string[] { $"{MainData}/level1" });
			await Assert.That(FilesNamed(platform, "sharedassets1.assets")).IsEquivalentTo(new string[] { $"{MainData}/sharedassets1.assets" });
			await Assert.That(platform.RequestResource("shared.resource")).IsEqualTo($"{MainData}/shared.resource");
		}
	}

	[Test]
	public async Task ApkWithMainAndPatchIsOneGame()
	{
		VirtualFileSystem fileSystem = CreateGame(main: true, patch: true);

		(PlatformGameStructure? platform, PlatformGameStructure? mixed) = Detect(fileSystem, Apk, Main, Patch);
		using (Assert.Multiple())
		{
			await Assert.That(platform!.GetType().Name).IsEqualTo("AndroidGameStructure");
			await Assert.That(mixed).IsNull().Because("both OBB folders belong to the Android structure");
			await Assert.That(platform.DataPaths).IsEquivalentTo(new string[] { ApkData, PatchData, MainData }, CollectionOrdering.Matching);
			await Assert.That(platform.Files.Select(pair => pair.Key)).IsEquivalentTo(new string[] { "level0", "level1", "level2", "level3", "sharedassets1.assets" });
		}
	}

	[Test]
	public async Task PatchObbOverridesTheMainObb()
	{
		VirtualFileSystem fileSystem = CreateGame(main: true, patch: true);

		(PlatformGameStructure? platform, _) = Detect(fileSystem, Apk, Main, Patch);
		using (Assert.Multiple())
		{
			// A game file present in both comes from the patch only, so it is loaded once.
			await Assert.That(FilesNamed(platform!, "level1")).IsEquivalentTo(new string[] { $"{PatchData}/level1" });
			await Assert.That(fileSystem.File.ReadAllBytes(FilesNamed(platform!, "level1")[0])).IsEquivalentTo(new byte[] { PatchMarker });
			// Files only one OBB has are kept from that OBB.
			await Assert.That(FilesNamed(platform!, "level2")).IsEquivalentTo(new string[] { $"{MainData}/level2" });
			await Assert.That(FilesNamed(platform!, "level3")).IsEquivalentTo(new string[] { $"{PatchData}/level3" });
			// Resources and dependencies are looked up through the data folders, patch first.
			await Assert.That(platform!.RequestResource("shared.resource")).IsEqualTo($"{PatchData}/shared.resource");
			await Assert.That(platform.RequestResource("sharedassets1.assets.resS")).IsEqualTo($"{MainData}/sharedassets1.assets.resS");
			await Assert.That(platform.RequestDependency("level1")).IsEqualTo($"{PatchData}/level1");
		}
	}

	[Test]
	public async Task LaterObbOverridesEarlierObbWhateverItsName()
	{
		// The structure only sees unpacked folders, so precedence follows the order of the paths; the loader puts
		// main files before patch files by name before unpacking (see AndroidObbLoadOrderTests).
		VirtualFileSystem fileSystem = CreateGame(main: true, patch: true);

		(PlatformGameStructure? platform, _) = Detect(fileSystem, Apk, Patch, Main);
		using (Assert.Multiple())
		{
			await Assert.That(platform!.DataPaths).IsEquivalentTo(new string[] { ApkData, MainData, PatchData }, CollectionOrdering.Matching);
			await Assert.That(FilesNamed(platform, "level1")).IsEquivalentTo(new string[] { $"{MainData}/level1" });
		}
	}

	[Test]
	public async Task ApkFilesAreNeverRemovedByTheObbPrecedence()
	{
		VirtualFileSystem fileSystem = CreateGame(main: true, patch: true);
		fileSystem.File.WriteAllBytes($"{ApkData}/level1", [0]);

		(PlatformGameStructure? platform, _) = Detect(fileSystem, Apk, Main, Patch);
		await Assert.That(FilesNamed(platform!, "level1")).IsEquivalentTo(new string[] { $"{ApkData}/level1", $"{PatchData}/level1" });
	}

	[Test]
	public async Task SingleObbKeepsDuplicateNamesAsBefore()
	{
		// With one OBB nothing is removed, exactly as before main and patch support existed.
		VirtualFileSystem fileSystem = CreateGame(main: true, patch: false);
		fileSystem.File.WriteAllBytes($"{ApkData}/level1", [0]);

		(PlatformGameStructure? platform, _) = Detect(fileSystem, Apk, Main);
		await Assert.That(FilesNamed(platform!, "level1")).IsEquivalentTo(new string[] { $"{ApkData}/level1", $"{MainData}/level1" });
	}

	[Test]
	public async Task TwoObbFoldersWithoutAnApkNoLongerThrow()
	{
		VirtualFileSystem fileSystem = CreateGame(main: true, patch: true);

		(PlatformGameStructure? platform, PlatformGameStructure? mixed) = Detect(fileSystem, Main, Patch);
		using (Assert.Multiple())
		{
			await Assert.That(platform).IsNull();
			await Assert.That(mixed).IsNotNull();
		}
	}
}
