using AssetRipper.Import.Platforms.Android;
using AssetRipper.IO.Files;
using TUnit.Assertions.Enums;

namespace AssetRipper.Export.Tests.AndroidImport;

internal class AndroidArchiveInspectorTests
{
	private static VirtualFileSystem CreateFileSystem(params (string Path, byte[] Content)[] files)
	{
		VirtualFileSystem fileSystem = new();
		fileSystem.Directory.Create("/files");
		foreach ((string path, byte[] content) in files)
		{
			fileSystem.File.WriteAllBytes(path, content);
		}
		return fileSystem;
	}

	[Test]
	public async Task ApkFactsAreRead()
	{
		VirtualFileSystem fileSystem = CreateFileSystem(("/files/game.apk", AndroidTestArchives.Apk(ManifestBuilder.Build("com.example.game", 42))));

		AndroidArchiveInfo info = AndroidArchiveInspector.Inspect("/files/game.apk", fileSystem);
		using (Assert.Multiple())
		{
			await Assert.That(info.Status).IsEqualTo(AndroidArchiveStatus.Readable);
			await Assert.That(info.HasUnityData).IsTrue();
			await Assert.That(info.HasApkRootFolders).IsTrue();
			await Assert.That(info.HasManifest).IsTrue();
			await Assert.That(info.Manifest!.PackageName).IsEqualTo("com.example.game");
			await Assert.That(info.Manifest.VersionCode).IsEqualTo(42);
		}
	}

	[Test]
	public async Task ObbFactsAreRead()
	{
		VirtualFileSystem fileSystem = CreateFileSystem(("/files/main.42.com.example.game.obb", AndroidTestArchives.Obb("level1")));

		AndroidArchiveInfo info = AndroidArchiveInspector.Inspect("/files/main.42.com.example.game.obb", fileSystem);
		using (Assert.Multiple())
		{
			await Assert.That(info.Status).IsEqualTo(AndroidArchiveStatus.Readable);
			await Assert.That(info.HasUnityData).IsTrue();
			await Assert.That(info.HasApkRootFolders).IsFalse();
			await Assert.That(info.HasManifest).IsFalse();
		}
	}

	[Test]
	public async Task WindowsSeparatorsInEntryNamesAreRecognized()
	{
		byte[] zip = AndroidTestArchives.Zip(("assets\\bin\\Data\\level1", [1]), ("lib\\arm64-v8a\\libmain.so", [2]));
		VirtualFileSystem fileSystem = CreateFileSystem(("/files/data.obb", zip));

		AndroidArchiveInfo info = AndroidArchiveInspector.Inspect("/files/data.obb", fileSystem);
		using (Assert.Multiple())
		{
			await Assert.That(info.HasUnityData).IsTrue();
			await Assert.That(info.HasApkRootFolders).IsTrue();
		}
	}

	[Test]
	public async Task GarbageManifestMakesOnlyTheManifestUnreadable()
	{
		byte[] zip = AndroidTestArchives.Apk([1, 2, 3, 4, 5, 6, 7, 8, 9]);
		VirtualFileSystem fileSystem = CreateFileSystem(("/files/game.apk", zip));

		AndroidArchiveInfo info = AndroidArchiveInspector.Inspect("/files/game.apk", fileSystem);
		using (Assert.Multiple())
		{
			await Assert.That(info.Status).IsEqualTo(AndroidArchiveStatus.Readable);
			await Assert.That(info.HasManifest).IsTrue();
			await Assert.That(info.Manifest).IsNull();
			await Assert.That(info.ManifestError).IsNotNull();
		}
	}

	[Test]
	public async Task MissingFileIsReported()
	{
		AndroidArchiveInfo info = AndroidArchiveInspector.Inspect("/files/missing.obb", CreateFileSystem());
		await Assert.That(info.Status).IsEqualTo(AndroidArchiveStatus.NotFound);
	}

	[Test]
	[Arguments(new byte[] { })]
	[Arguments(new byte[] { 0x50, 0x4B })]
	[Arguments(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 })]
	public async Task FilesWithoutAZipSignatureAreNotArchives(byte[] content)
	{
		VirtualFileSystem fileSystem = CreateFileSystem(("/files/data.obb", content));

		AndroidArchiveInfo info = AndroidArchiveInspector.Inspect("/files/data.obb", fileSystem);
		await Assert.That(info.Status).IsEqualTo(AndroidArchiveStatus.NotAZipArchive);
	}

	[Test]
	public async Task DamagedArchiveIsUnreadableWithoutThrowing()
	{
		byte[] zip = AndroidTestArchives.Obb("level1");
		// Keep the local header signature but destroy the rest, including the central directory.
		for (int i = 4; i < zip.Length; i++)
		{
			zip[i] = 0xEE;
		}
		VirtualFileSystem fileSystem = CreateFileSystem(("/files/data.obb", zip));

		AndroidArchiveInfo info = AndroidArchiveInspector.Inspect("/files/data.obb", fileSystem);
		using (Assert.Multiple())
		{
			await Assert.That(info.Status).IsNotEqualTo(AndroidArchiveStatus.NotAZipArchive);
			await Assert.That(info.HasUnityData).IsFalse();
		}
	}

	[Test]
	public async Task ValidateInspectsAndPairsRealArchives()
	{
		VirtualFileSystem fileSystem = CreateFileSystem(
			("/files/game.apk", AndroidTestArchives.Apk(ManifestBuilder.Build("com.example.game", 45))),
			("/files/main.40.com.example.game.obb", AndroidTestArchives.Obb("level1", "sharedassets1.assets")),
			("/files/patch.45.com.example.game.obb", AndroidTestArchives.Obb("level1")));

		// Paths pasted with quotes and spaces, the patch before the main file.
		ApkObbPairingResult result = ApkObbPairing.Validate(
			" \"/files/game.apk\" ",
			["/files/patch.45.com.example.game.obb", "\"/files/main.40.com.example.game.obb\""],
			fileSystem);

		using (Assert.Multiple())
		{
			await Assert.That(result.CanLoad).IsTrue();
			await Assert.That(result.Apk.PackageName).IsEqualTo("com.example.game");
			await Assert.That(result.Apk.VersionCode).IsEqualTo(45);
			await Assert.That(result.Obbs[0].Role).IsEqualTo(ObbRole.Patch);
			await Assert.That(result.Obbs[1].Role).IsEqualTo(ObbRole.Main);
			await Assert.That(result.Obbs[1].Has(AndroidImportIssueCode.VersionCodeMismatch)).IsTrue();
			await Assert.That(result.GetLoadOrder()).IsEquivalentTo(
				new string[] { "/files/game.apk", "/files/main.40.com.example.game.obb", "/files/patch.45.com.example.game.obb" },
				CollectionOrdering.Matching);
		}
	}

	[Test]
	public async Task ValidateReportsAnObbFromAnotherGame()
	{
		VirtualFileSystem fileSystem = CreateFileSystem(
			("/files/game.apk", AndroidTestArchives.Apk(ManifestBuilder.Build("com.example.game", 45, utf8: true))),
			("/files/main.45.com.example.other.obb", AndroidTestArchives.Obb("level1")));

		ApkObbPairingResult result = ApkObbPairing.Validate("/files/game.apk", ["/files/main.45.com.example.other.obb"], fileSystem);

		using (Assert.Multiple())
		{
			await Assert.That(result.CanLoad).IsFalse();
			await Assert.That(result.Obbs[0].Has(AndroidImportIssueCode.PackageMismatch)).IsTrue();
		}
	}
}
