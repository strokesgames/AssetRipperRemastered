using AssetRipper.Import.Platforms.Android;
using TUnit.Assertions.Enums;

namespace AssetRipper.Export.Tests.AndroidImport;

internal class ApkObbPairingTests
{
	private const string Package = "com.example.game";
	private const string ApkPath = "/files/game.apk";
	private const string MainName = "main.42.com.example.game.obb";
	private const string PatchName = "patch.42.com.example.game.obb";

	private static AndroidArchiveInfo Apk(string? package = Package, int? versionCode = 42, bool hasManifest = true, bool hasData = true, bool hasApkFolders = true, string path = ApkPath)
	{
		AndroidManifestInfo? manifest = hasManifest ? new AndroidManifestInfo(package, versionCode, "1.0") : null;
		return new AndroidArchiveInfo(path, AndroidArchiveStatus.Readable, null, hasData, hasApkFolders, hasManifest, manifest, null);
	}

	private static AndroidArchiveInfo Obb(string name, bool hasData = true, bool hasApkFolders = false)
	{
		return new AndroidArchiveInfo($"/files/{name}", AndroidArchiveStatus.Readable, null, hasData, hasApkFolders, false, null, null);
	}

	private static async Task AssertIssue(AndroidPackageFileReport file, AndroidImportIssueCode code, AndroidImportSeverity severity)
	{
		AndroidImportIssue? issue = file.Issues.FirstOrDefault(issue => issue.Code == code);
		await Assert.That(issue).IsNotNull().Because($"{file.Path} should report {code}");
		await Assert.That(issue!.Severity).IsEqualTo(severity);
	}

	[Test]
	public async Task ApkAloneCanBeLoaded()
	{
		ApkObbPairingResult result = ApkObbPairing.Pair(Apk(), []);

		using (Assert.Multiple())
		{
			await Assert.That(result.CanLoad).IsTrue();
			await Assert.That(result.Apk.Issues).IsEmpty();
			await Assert.That(result.Apk.PackageName).IsEqualTo(Package);
			await Assert.That(result.GetLoadOrder()).IsEquivalentTo(new string[] { ApkPath }, CollectionOrdering.Matching);
		}
	}

	[Test]
	public async Task MainAndPatchArePairedAndLoadedInRoleOrder()
	{
		// The patch is given first; the load order must still put the main file before the patch.
		ApkObbPairingResult result = ApkObbPairing.Pair(Apk(), [Obb(PatchName), Obb(MainName)]);

		using (Assert.Multiple())
		{
			await Assert.That(result.CanLoad).IsTrue();
			await Assert.That(result.Obbs[0].Role).IsEqualTo(ObbRole.Patch);
			await Assert.That(result.Obbs[1].Role).IsEqualTo(ObbRole.Main);
			await Assert.That(result.Files.SelectMany(file => file.Issues)).IsEmpty();
			await Assert.That(result.GetLoadOrder()).IsEquivalentTo(new string[] { ApkPath, $"/files/{MainName}", $"/files/{PatchName}" }, CollectionOrdering.Matching);
		}
	}

	[Test]
	public async Task ApkWithMainOnlyCanBeLoaded()
	{
		ApkObbPairingResult result = ApkObbPairing.Pair(Apk(), [Obb(MainName)]);

		using (Assert.Multiple())
		{
			await Assert.That(result.CanLoad).IsTrue();
			await Assert.That(result.MainObb).IsNotNull();
			await Assert.That(result.PatchObb).IsNull();
			await Assert.That(result.GetLoadOrder()).IsEquivalentTo(new string[] { ApkPath, $"/files/{MainName}" }, CollectionOrdering.Matching);
		}
	}

	[Test]
	public async Task PackageMismatchIsAnError()
	{
		ApkObbPairingResult result = ApkObbPairing.Pair(Apk(), [Obb("main.42.com.other.game.obb")]);

		using (Assert.Multiple())
		{
			await Assert.That(result.CanLoad).IsFalse();
			await AssertIssue(result.Obbs[0], AndroidImportIssueCode.PackageMismatch, AndroidImportSeverity.Error);
			await Assert.That(result.Obbs[0].Issues[0].Arguments).IsEquivalentTo(new string[] { "com.other.game", Package }, CollectionOrdering.Matching);
			await Assert.That(result.GetLoadOrder()).IsEmpty();
		}
	}

	[Test]
	public async Task OlderMainVersionCodeIsOnlyAWarning()
	{
		ApkObbPairingResult result = ApkObbPairing.Pair(Apk(versionCode: 45), [Obb("main.40.com.example.game.obb"), Obb("patch.45.com.example.game.obb")]);

		using (Assert.Multiple())
		{
			await Assert.That(result.CanLoad).IsTrue();
			await AssertIssue(result.Obbs[0], AndroidImportIssueCode.VersionCodeMismatch, AndroidImportSeverity.Warning);
			await Assert.That(result.Obbs[0].Issues[0].Arguments).IsEquivalentTo(new string[] { "40", "45" }, CollectionOrdering.Matching);
			await Assert.That(result.Obbs[1].Issues).IsEmpty();
		}
	}

	[Test]
	public async Task PatchWithoutMainIsAllowedWithAWarning()
	{
		ApkObbPairingResult result = ApkObbPairing.Pair(Apk(), [Obb(PatchName)]);

		using (Assert.Multiple())
		{
			await Assert.That(result.CanLoad).IsTrue();
			await Assert.That(result.PatchObb).IsNotNull();
			await AssertIssue(result.Obbs[0], AndroidImportIssueCode.PatchWithoutMain, AndroidImportSeverity.Warning);
			await Assert.That(result.GetLoadOrder()).IsEquivalentTo(new string[] { ApkPath, $"/files/{PatchName}" }, CollectionOrdering.Matching);
		}
	}

	[Test]
	public async Task NonstandardNamesTakeTheFreeRolesInOrder()
	{
		ApkObbPairingResult result = ApkObbPairing.Pair(Apk(), [Obb("game_data.obb"), Obb("game_update.obb"), Obb("extra.obb")]);

		using (Assert.Multiple())
		{
			await Assert.That(result.Obbs[0].Role).IsEqualTo(ObbRole.Main);
			await Assert.That(result.Obbs[1].Role).IsEqualTo(ObbRole.Patch);
			await Assert.That(result.Obbs[2].Role).IsNull();
			await AssertIssue(result.Obbs[0], AndroidImportIssueCode.NonStandardObbName, AndroidImportSeverity.Warning);
			await AssertIssue(result.Obbs[1], AndroidImportIssueCode.NonStandardObbName, AndroidImportSeverity.Warning);
			await AssertIssue(result.Obbs[2], AndroidImportIssueCode.NoFreeRole, AndroidImportSeverity.Error);
			await Assert.That(result.CanLoad).IsFalse();
		}
	}

	[Test]
	public async Task NonstandardNameDoesNotTakeTheRoleOfAProperlyNamedFile()
	{
		ApkObbPairingResult result = ApkObbPairing.Pair(Apk(), [Obb("game_data.obb"), Obb(MainName)]);

		using (Assert.Multiple())
		{
			await Assert.That(result.CanLoad).IsTrue();
			await Assert.That(result.Obbs[0].Role).IsEqualTo(ObbRole.Patch);
			await Assert.That(result.Obbs[1].Role).IsEqualTo(ObbRole.Main);
			await Assert.That(result.Obbs[0].FollowsObbNamingConvention).IsFalse();
			await Assert.That(result.Obbs[0].PackageName).IsNull();
		}
	}

	[Test]
	public async Task NonstandardNameWithInvalidContentsGetsNoRole()
	{
		ApkObbPairingResult result = ApkObbPairing.Pair(Apk(), [Obb("game_data.obb", hasData: false)]);

		using (Assert.Multiple())
		{
			await Assert.That(result.CanLoad).IsFalse();
			await Assert.That(result.Obbs[0].Role).IsNull();
			await AssertIssue(result.Obbs[0], AndroidImportIssueCode.MissingUnityData, AndroidImportSeverity.Error);
			await Assert.That(result.Obbs[0].Has(AndroidImportIssueCode.NonStandardObbName)).IsFalse();
		}
	}

	[Test]
	public async Task TwoMainFilesAreAnError()
	{
		ApkObbPairingResult result = ApkObbPairing.Pair(Apk(), [Obb(MainName), Obb("main.41.com.example.game.obb")]);

		using (Assert.Multiple())
		{
			await Assert.That(result.CanLoad).IsFalse();
			await Assert.That(result.Obbs[0].Issues.Where(issue => issue.Severity == AndroidImportSeverity.Error)).IsEmpty();
			await AssertIssue(result.Obbs[1], AndroidImportIssueCode.DuplicateRole, AndroidImportSeverity.Error);
			await Assert.That(result.MainObb!.Path).IsEqualTo($"/files/{MainName}");
		}
	}

	[Test]
	public async Task TwoPatchFilesAreAnError()
	{
		ApkObbPairingResult result = ApkObbPairing.Pair(Apk(), [Obb(MainName), Obb(PatchName), Obb("patch.43.com.example.game.obb")]);

		using (Assert.Multiple())
		{
			await Assert.That(result.CanLoad).IsFalse();
			await AssertIssue(result.Obbs[2], AndroidImportIssueCode.DuplicateRole, AndroidImportSeverity.Error);
		}
	}

	[Test]
	public async Task TheSameFileTwiceIsAnError()
	{
		ApkObbPairingResult result = ApkObbPairing.Pair(Apk(), [Obb(MainName), Obb(MainName)]);

		using (Assert.Multiple())
		{
			await Assert.That(result.CanLoad).IsFalse();
			await AssertIssue(result.Obbs[1], AndroidImportIssueCode.DuplicateFile, AndroidImportSeverity.Error);
			await Assert.That(result.Obbs[1].Issues).Count().IsEqualTo(1);
		}
	}

	[Test]
	public async Task TheApkGivenAsAnObbIsAnError()
	{
		ApkObbPairingResult result = ApkObbPairing.Pair(Apk(), [new AndroidArchiveInfo(ApkPath, AndroidArchiveStatus.Readable, null, true, true, true, null, null)]);

		using (Assert.Multiple())
		{
			await Assert.That(result.CanLoad).IsFalse();
			await AssertIssue(result.Obbs[0], AndroidImportIssueCode.DuplicateFile, AndroidImportSeverity.Error);
		}
	}

	[Test]
	public async Task ObbWithoutUnityDataIsAnError()
	{
		ApkObbPairingResult result = ApkObbPairing.Pair(Apk(), [Obb(MainName, hasData: false)]);

		using (Assert.Multiple())
		{
			await Assert.That(result.CanLoad).IsFalse();
			await AssertIssue(result.Obbs[0], AndroidImportIssueCode.MissingUnityData, AndroidImportSeverity.Error);
		}
	}

	[Test]
	public async Task ObbThatLooksLikeAnApkIsAnError()
	{
		ApkObbPairingResult result = ApkObbPairing.Pair(Apk(), [Obb(MainName, hasApkFolders: true)]);

		using (Assert.Multiple())
		{
			await Assert.That(result.CanLoad).IsFalse();
			await AssertIssue(result.Obbs[0], AndroidImportIssueCode.ObbLooksLikeApk, AndroidImportSeverity.Error);
		}
	}

	[Test]
	[Arguments(AndroidArchiveStatus.NotFound, AndroidImportIssueCode.FileNotFound)]
	[Arguments(AndroidArchiveStatus.NotAZipArchive, AndroidImportIssueCode.NotAZipArchive)]
	[Arguments(AndroidArchiveStatus.Unreadable, AndroidImportIssueCode.ArchiveUnreadable)]
	public async Task UnreadableFilesAreErrors(AndroidArchiveStatus status, AndroidImportIssueCode code)
	{
		AndroidArchiveInfo obb = AndroidArchiveInfo.Failed($"/files/{MainName}", status, "detail");
		AndroidArchiveInfo apk = AndroidArchiveInfo.Failed(ApkPath, status, "detail");
		ApkObbPairingResult result = ApkObbPairing.Pair(apk, [obb]);

		using (Assert.Multiple())
		{
			await Assert.That(result.CanLoad).IsFalse();
			await AssertIssue(result.Apk, code, AndroidImportSeverity.Error);
			await AssertIssue(result.Obbs[0], code, AndroidImportSeverity.Error);
			await Assert.That(result.Apk.Issues).Count().IsEqualTo(1);
		}
	}

	[Test]
	[Arguments("/files/main.42.com.example.game.OBB")]
	[Arguments("/files/main.42.com.example.game.zip")]
	[Arguments("/files/main_data")]
	public async Task ObbExtensionsTheLoaderDoesNotUnpackAreErrors(string path)
	{
		AndroidArchiveInfo obb = new(path, AndroidArchiveStatus.Readable, null, true, false, false, null, null);
		ApkObbPairingResult result = ApkObbPairing.Pair(Apk(), [obb]);

		using (Assert.Multiple())
		{
			await Assert.That(result.CanLoad).IsFalse();
			await AssertIssue(result.Obbs[0], AndroidImportIssueCode.UnsupportedExtension, AndroidImportSeverity.Error);
		}
	}

	[Test]
	[Arguments("/files/game.APK")]
	[Arguments("/files/game.xapk")]
	[Arguments("/files/game.zip")]
	public async Task ApkExtensionsTheLoaderDoesNotUnpackAreErrors(string path)
	{
		ApkObbPairingResult result = ApkObbPairing.Pair(Apk(path: path), []);

		using (Assert.Multiple())
		{
			await Assert.That(result.CanLoad).IsFalse();
			await AssertIssue(result.Apk, AndroidImportIssueCode.UnsupportedExtension, AndroidImportSeverity.Error);
		}
	}

	[Test]
	public async Task ApkWithoutManifestCanStillBeLoaded()
	{
		ApkObbPairingResult result = ApkObbPairing.Pair(Apk(hasManifest: false), [Obb("main.1.com.anything.obb")]);

		using (Assert.Multiple())
		{
			await Assert.That(result.CanLoad).IsTrue();
			await AssertIssue(result.Apk, AndroidImportIssueCode.ManifestMissing, AndroidImportSeverity.Warning);
			await Assert.That(result.Obbs[0].Issues).IsEmpty();
		}
	}

	[Test]
	public async Task UnreadableManifestIsAWarning()
	{
		AndroidArchiveInfo apk = new(ApkPath, AndroidArchiveStatus.Readable, null, true, true, true, null, "bad chunk");
		ApkObbPairingResult result = ApkObbPairing.Pair(apk, []);

		using (Assert.Multiple())
		{
			await Assert.That(result.CanLoad).IsTrue();
			await AssertIssue(result.Apk, AndroidImportIssueCode.ManifestUnreadable, AndroidImportSeverity.Warning);
			await Assert.That(result.Apk.Issues[0].Arguments).IsEquivalentTo(new string[] { "bad chunk" }, CollectionOrdering.Matching);
		}
	}

	[Test]
	public async Task ManifestWithoutPackageIsAWarning()
	{
		ApkObbPairingResult result = ApkObbPairing.Pair(Apk(package: null), []);

		using (Assert.Multiple())
		{
			await Assert.That(result.CanLoad).IsTrue();
			await AssertIssue(result.Apk, AndroidImportIssueCode.ManifestUnreadable, AndroidImportSeverity.Warning);
		}
	}

	[Test]
	public async Task WithoutAnApkPackageTheObbPackagesMustAgree()
	{
		ApkObbPairingResult result = ApkObbPairing.Pair(Apk(hasManifest: false), [Obb("main.1.com.first.game.obb"), Obb("patch.1.com.second.game.obb")]);

		using (Assert.Multiple())
		{
			await Assert.That(result.CanLoad).IsFalse();
			await AssertIssue(result.Obbs[1], AndroidImportIssueCode.PackageMismatch, AndroidImportSeverity.Error);
			await Assert.That(result.Obbs[0].HasErrors).IsFalse();
		}
	}

	[Test]
	public async Task MissingApkIsAnError()
	{
		ApkObbPairingResult result = ApkObbPairing.Pair(null, [Obb(MainName)]);

		using (Assert.Multiple())
		{
			await Assert.That(result.CanLoad).IsFalse();
			await AssertIssue(result.Apk, AndroidImportIssueCode.ApkNotSpecified, AndroidImportSeverity.Error);
			await Assert.That(result.Obbs[0].Role).IsEqualTo(ObbRole.Main);
		}
	}

	[Test]
	public async Task ApkWithoutUnityDataOrApkFoldersIsAnError()
	{
		ApkObbPairingResult result = ApkObbPairing.Pair(Apk(hasData: false, hasApkFolders: false), []);

		using (Assert.Multiple())
		{
			await Assert.That(result.CanLoad).IsFalse();
			await AssertIssue(result.Apk, AndroidImportIssueCode.MissingUnityData, AndroidImportSeverity.Error);
			await AssertIssue(result.Apk, AndroidImportIssueCode.NotRecognizedAsApk, AndroidImportSeverity.Error);
		}
	}
}
