using AssetRipper.Export.Configuration;
using AssetRipper.Import.Platforms.Android;
using AssetRipper.Import.Structure;
using AssetRipper.IO.Files;
using TUnit.Assertions.Enums;

namespace AssetRipper.Export.Tests.AndroidImport;

internal class AndroidObbLoadOrderTests
{
	private const string Main = "/files/main.42.com.example.game.obb";
	private const string Patch = "/files/patch.42.com.example.game.obb";

	[Test]
	public async Task MainIsMovedBeforePatch()
	{
		IReadOnlyList<string> arranged = AndroidObbLoadOrder.Arrange(["/files/game.apk", Patch, Main], new VirtualFileSystem());
		await Assert.That(arranged).IsEquivalentTo(new string[] { "/files/game.apk", Main, Patch }, CollectionOrdering.Matching);
	}

	[Test]
	public async Task OnlyObbSlotsChange()
	{
		IReadOnlyList<string> arranged = AndroidObbLoadOrder.Arrange([Patch, "/files/game.apk", "/files/other.obb", Main], new VirtualFileSystem());
		await Assert.That(arranged).IsEquivalentTo(new string[] { Main, "/files/game.apk", "/files/other.obb", Patch }, CollectionOrdering.Matching);
	}

	[Test]
	public async Task ApkAndASingleObbAreUnchanged()
	{
		string[] paths = [Patch, "/files/game.apk"];
		IReadOnlyList<string> arranged = AndroidObbLoadOrder.Arrange(paths, new VirtualFileSystem());
		await Assert.That(arranged).IsEquivalentTo(paths, CollectionOrdering.Matching);
	}

	[Test]
	public async Task NonstandardNamesKeepTheirOrder()
	{
		string[] paths = ["/files/game.apk", "/files/update.obb", "/files/data.obb"];
		IReadOnlyList<string> arranged = AndroidObbLoadOrder.Arrange(paths, new VirtualFileSystem());
		await Assert.That(arranged).IsEquivalentTo(paths, CollectionOrdering.Matching);
	}

	[Test]
	public async Task LoadingTheFilesLetsThePatchOverrideTheMainWhateverTheSelectionOrder()
	{
		const byte MainMarker = 1;
		const byte PatchMarker = 2;
		VirtualFileSystem fileSystem = new();
		fileSystem.Directory.Create("/files");
		AndroidTestArchives.WriteFile(fileSystem, "/files/game.apk", AndroidTestArchives.Apk(ManifestBuilder.Build()));
		AndroidTestArchives.WriteFile(fileSystem, Main, AndroidTestArchives.Obb(MainMarker, "level1", "level2"));
		AndroidTestArchives.WriteFile(fileSystem, Patch, AndroidTestArchives.Obb(PatchMarker, "level1"));

		// The same call the Load File command makes, with the patch selected first.
		using GameStructure structure = GameStructure.Load([Patch, "/files/game.apk", Main], fileSystem, new FullConfiguration());

		string[] level1 = structure.PlatformStructure!.Files.Where(pair => pair.Key == "level1").Select(pair => pair.Value).ToArray();
		string[] level2 = structure.PlatformStructure.Files.Where(pair => pair.Key == "level2").Select(pair => pair.Value).ToArray();
		using (Assert.Multiple())
		{
			await Assert.That(structure.PlatformStructure.GetType().Name).IsEqualTo("AndroidGameStructure");
			await Assert.That(structure.MixedStructure).IsNull();
			await Assert.That(structure.PlatformStructure.DataPaths).Count().IsEqualTo(3);
			await Assert.That(level1).Count().IsEqualTo(1);
			await Assert.That(fileSystem.File.ReadAllBytes(level1[0])).IsEquivalentTo(new byte[] { PatchMarker });
			await Assert.That(fileSystem.File.ReadAllBytes(level2[0])).IsEquivalentTo(new byte[] { MainMarker });
		}
	}

	[Test]
	public async Task LoadingAnApkAloneUsesOnlyTheApk()
	{
		VirtualFileSystem fileSystem = new();
		fileSystem.Directory.Create("/files");
		AndroidTestArchives.WriteFile(fileSystem, "/files/game.apk", AndroidTestArchives.Apk(ManifestBuilder.Build()));

		// The same call the Load File command makes for a single APK.
		using GameStructure structure = GameStructure.Load(["/files/game.apk"], fileSystem, new FullConfiguration());

		using (Assert.Multiple())
		{
			await Assert.That(structure.PlatformStructure!.GetType().Name).IsEqualTo("AndroidGameStructure");
			await Assert.That(structure.MixedStructure).IsNull();
			await Assert.That(structure.PlatformStructure.DataPaths).Count().IsEqualTo(1);
			await Assert.That(structure.PlatformStructure.Files.Select(pair => pair.Key)).IsEquivalentTo(new string[] { "level0" });
		}
	}

	[Test]
	public async Task LoadingAnApkWithOneObbKeepsEveryCopyAsBefore()
	{
		const byte ObbMarker = 1;
		VirtualFileSystem fileSystem = new();
		fileSystem.Directory.Create("/files");
		AndroidTestArchives.WriteFile(fileSystem, "/files/game.apk", AndroidTestArchives.Apk(ManifestBuilder.Build()));
		AndroidTestArchives.WriteFile(fileSystem, Main, AndroidTestArchives.Obb(ObbMarker, "level0", "level1"));

		// With a single OBB nothing is overridden, so a name present in both the APK and the OBB is collected twice, as it was before.
		using GameStructure structure = GameStructure.Load([Main, "/files/game.apk"], fileSystem, new FullConfiguration());

		using (Assert.Multiple())
		{
			await Assert.That(structure.PlatformStructure!.GetType().Name).IsEqualTo("AndroidGameStructure");
			await Assert.That(structure.MixedStructure).IsNull();
			await Assert.That(structure.PlatformStructure.DataPaths).Count().IsEqualTo(2);
			await Assert.That(structure.PlatformStructure.Files.Select(pair => pair.Key)).IsEquivalentTo(new string[] { "level0", "level0", "level1" });
		}
	}
}
