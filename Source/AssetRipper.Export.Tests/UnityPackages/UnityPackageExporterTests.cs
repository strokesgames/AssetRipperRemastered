using AssetRipper.Export;
using AssetRipper.Export.Configuration;
using AssetRipper.Export.UnityProjects;
using AssetRipper.Export.UnityProjects.UnityPackages;
using AssetRipper.Import.AssetCreation;
using AssetRipper.Import.Structure.Assembly.Serializable;
using AssetRipper.Import.Structure.Assembly.TypeTrees;
using AssetRipper.IO.Files;
using AssetRipper.IO.Files.SerializedFiles.Parser.TypeTrees;
using AssetRipper.Processing;
using System.Text;
using TUnit.Assertions.Enums;

namespace AssetRipper.Export.Tests.UnityPackages;

internal class UnityPackageExporterTests
{
	private const int PlayerSettingsClassId = 129;

	[Test]
	[Arguments("My Game", "My Game.unitypackage")]
	[Arguments("Folder/Game: Deluxe", "Folder_Game_ Deluxe.unitypackage")]
	[Arguments("[Beta], v2", "_Beta__ v2.unitypackage")]
	[Arguments("  Spaced Name. ", "Spaced Name.unitypackage")]
	[Arguments("con", "con_.unitypackage")]
	[Arguments("Ünïcødé 游戏", "Ünïcødé 游戏.unitypackage")]
	[Arguments("", "ExportedProject.unitypackage")]
	[Arguments("   ", "ExportedProject.unitypackage")]
	[Arguments("..", "ExportedProject.unitypackage")]
	[Arguments(null, "ExportedProject.unitypackage")]
	public async Task PackageFileNameIsValidOnEveryPlatform(string? name, string expected)
	{
		await Assert.That(UnityPackageExporter.GetPackageFileName(name)).IsEqualTo(expected);
	}

	[Test]
	public async Task LongNamesAreShortenedWithoutSplittingACharacter()
	{
		using (Assert.Multiple())
		{
			await Assert.That(UnityPackageExporter.GetPackageFileName(new string('a', 150))).IsEqualTo(new string('a', 100) + ".unitypackage");
			await Assert.That(UnityPackageExporter.GetPackageFileName(new string('a', 99) + "\U0001F600 tail")).IsEqualTo(new string('a', 99) + ".unitypackage");
			await Assert.That(UnityPackageExporter.GetPackageFileName(new string('\u6E38', 100))).IsEqualTo(new string('\u6E38', 66) + ".unitypackage")
				.Because("a name of three-byte characters stays within the 255-byte file name limit of Linux, also with the temporary suffix");
		}
	}

	[Test]
	public async Task ProductNameFromPlayerSettingsNamesThePackage()
	{
		TestGame game = new();
		TypeTree tree = new();
		tree.Nodes.Add(new("PlayerSettings", "Base", 0, false));
		tree.Nodes.Add(new("string", "productName", 1, false));
		tree.Nodes.Add(new("Array", "Array", 2, false));
		tree.Nodes.Add(new("int", "size", 3, false));
		tree.Nodes.Add(new("char", "data", 3, false));
		await Assert.That(TypeTreeNodeStruct.TryMakeFromTypeTree(tree, out TypeTreeNodeStruct root)).IsTrue();
		TypeTreeObject playerSettings = game.Collection.CreateAsset(PlayerSettingsClassId, (assetInfo) => TypeTreeObject.Create(assetInfo, root, ITypeResolver.Null));
		playerSettings.ReleaseFields["productName"].AsString = "Space Game: Deluxe";

		await Assert.That(UnityPackageExporter.GetPackageFileName(game.CreateGameData())).IsEqualTo("Space Game_ Deluxe.unitypackage");
	}

	[Test]
	public async Task GameWithoutANameUsesTheDefaultName()
	{
		await Assert.That(UnityPackageExporter.GetPackageFileName(new TestGame().CreateGameData())).IsEqualTo("ExportedProject.unitypackage");
	}

	[Test]
	public async Task ExportLeavesOnlyThePackageInTheDestination()
	{
		string root = CreateTemporaryDirectory(nameof(ExportLeavesOnlyThePackageInTheDestination));
		try
		{
			string destination = Path.Combine(root, "Out Folder");
			string packagePath = Path.Combine(destination, "Game.unitypackage");
			RecordingExportHandler handler = new();

			UnityPackageWriteResult result = UnityPackageExporter.Export(handler, new TestGame().CreateGameData(), packagePath);

			using (Assert.Multiple())
			{
				await Assert.That(Directory.GetFileSystemEntries(destination)).IsEquivalentTo([packagePath]);
				await Assert.That(Path.GetDirectoryName(handler.ExportRootPath)).IsEqualTo(destination).Because("the staging folder sits beside the package");
				await Assert.That(Path.GetFileName(handler.ExportRootPath)!.StartsWith(UnityPackageExporter.StagingFolderPrefix, StringComparison.Ordinal)).IsTrue();
				await Assert.That(handler.StagedAssetsExisted).IsTrue();
				await Assert.That(Directory.Exists(handler.ExportRootPath)).IsFalse();
			}

			UnityPackageArchive archive = UnityPackageArchive.Read(File.ReadAllBytes(packagePath));
			string parentGuid = archive.GuidOf(TestGame.ParentPathname);
			using (Assert.Multiple())
			{
				await Assert.That(archive.Items.Count).IsEqualTo(result.Entries.Count);
				await Assert.That(Encoding.UTF8.GetString(archive.FindByPathname(TestGame.VariantPathname)!.Asset!)).Contains($"guid: {parentGuid}");
			}
		}
		finally
		{
			Directory.Delete(root, true);
		}
	}

	[Test]
	public async Task ExistingPackageIsReplacedAfterASuccessfulExport()
	{
		string root = CreateTemporaryDirectory(nameof(ExistingPackageIsReplacedAfterASuccessfulExport));
		try
		{
			string packagePath = Path.Combine(root, "Game.unitypackage");
			File.WriteAllText(packagePath, "old package");

			UnityPackageExporter.Export(new ExportHandler(new()), new TestGame().CreateGameData(), packagePath);

			UnityPackageArchive archive = UnityPackageArchive.Read(File.ReadAllBytes(packagePath));
			using (Assert.Multiple())
			{
				await Assert.That(archive.FindByPathname(TestGame.VariantPathname)).IsNotNull();
				await Assert.That(Directory.GetFileSystemEntries(root)).IsEquivalentTo([packagePath]);
			}
		}
		finally
		{
			Directory.Delete(root, true);
		}
	}

	[Test]
	public async Task FailedExportKeepsTheExistingPackageAndRemovesTheStagingFolder()
	{
		string root = CreateTemporaryDirectory(nameof(FailedExportKeepsTheExistingPackageAndRemovesTheStagingFolder));
		try
		{
			string packagePath = Path.Combine(root, "Game.unitypackage");
			byte[] oldPackage = Encoding.UTF8.GetBytes("old package");
			File.WriteAllBytes(packagePath, oldPackage);
			FailingExportHandler handler = new();

			await Assert.That(() => UnityPackageExporter.Export(handler, new TestGame().CreateGameData(), packagePath)).Throws<IOException>();

			using (Assert.Multiple())
			{
				await Assert.That(handler.StagedAssetsExisted).IsTrue().Because("the failure happens after the project was staged");
				await Assert.That(File.ReadAllBytes(packagePath).SequenceEqual(oldPackage)).IsTrue();
				await Assert.That(Directory.GetFileSystemEntries(root)).IsEquivalentTo([packagePath]);
			}
		}
		finally
		{
			Directory.Delete(root, true);
		}
	}

	[Test]
	public async Task FailedPackingKeepsTheExistingPackageAndRemovesTheTemporaryFile()
	{
		string root = CreateTemporaryDirectory(nameof(FailedPackingKeepsTheExistingPackageAndRemovesTheTemporaryFile));
		try
		{
			string packagePath = Path.Combine(root, "Game.unitypackage");
			byte[] oldPackage = Encoding.UTF8.GetBytes("old package");
			File.WriteAllBytes(packagePath, oldPackage);
			AssetsRemovingExportHandler handler = new();

			await Assert.That(() => UnityPackageExporter.Export(handler, new TestGame().CreateGameData(), packagePath)).Throws<DirectoryNotFoundException>()
				.Because("the writer fails after the temporary file was created");

			using (Assert.Multiple())
			{
				await Assert.That(File.ReadAllBytes(packagePath).SequenceEqual(oldPackage)).IsTrue();
				await Assert.That(Directory.GetFileSystemEntries(root)).IsEquivalentTo([packagePath]);
			}
		}
		finally
		{
			Directory.Delete(root, true);
		}
	}

	[Test]
	public async Task CancelledExportKeepsTheExistingPackageAndRemovesItsTemporaryFiles()
	{
		string root = CreateTemporaryDirectory(nameof(CancelledExportKeepsTheExistingPackageAndRemovesItsTemporaryFiles));
		try
		{
			string packagePath = Path.Combine(root, "Game.unitypackage");
			byte[] oldPackage = Encoding.UTF8.GetBytes("old package");
			File.WriteAllBytes(packagePath, oldPackage);
			using ExportControl control = new();
			control.Cancel();

			await Assert.That(() => UnityPackageExporter.Export(new ExportHandler(new()), new TestGame().CreateGameData(), packagePath, control))
				.Throws<OperationCanceledException>();

			using (Assert.Multiple())
			{
				await Assert.That(File.ReadAllBytes(packagePath).SequenceEqual(oldPackage)).IsTrue();
				await Assert.That(Directory.GetFileSystemEntries(root)).IsEquivalentTo([packagePath])
					.Because("the staging folder and the temporary package are removed");
			}
		}
		finally
		{
			Directory.Delete(root, true);
		}
	}

	[Test]
	public async Task CancelWhilePackingKeepsTheExistingPackage()
	{
		string root = CreateTemporaryDirectory(nameof(CancelWhilePackingKeepsTheExistingPackage));
		try
		{
			string packagePath = Path.Combine(root, "Game.unitypackage");
			byte[] oldPackage = Encoding.UTF8.GetBytes("old package");
			File.WriteAllBytes(packagePath, oldPackage);
			using ExportControl control = new();
			bool cancelledWhilePacking = false;
			control.ProgressReported += (_, _) =>
			{
				if (control.GetSnapshot().Phase == "Packing the Unity package" && control.Cancel())
				{
					cancelledWhilePacking = true;
				}
			};

			await Assert.That(() => UnityPackageExporter.Export(new ExportHandler(new()), new TestGame().CreateGameData(), packagePath, control))
				.Throws<OperationCanceledException>();

			using (Assert.Multiple())
			{
				await Assert.That(cancelledWhilePacking).IsTrue().Because("the cancel must arrive after the first packed entry");
				await Assert.That(File.ReadAllBytes(packagePath).SequenceEqual(oldPackage)).IsTrue();
				await Assert.That(Directory.GetFileSystemEntries(root)).IsEquivalentTo([packagePath]);
			}
		}
		finally
		{
			Directory.Delete(root, true);
		}
	}

	[Test]
	public async Task ControlledExportWritesThePackageAndReportsPackingProgress()
	{
		string root = CreateTemporaryDirectory(nameof(ControlledExportWritesThePackageAndReportsPackingProgress));
		try
		{
			string packagePath = Path.Combine(root, "Game.unitypackage");
			using ExportControl control = new();

			UnityPackageWriteResult result = UnityPackageExporter.Export(new ExportHandler(new()), new TestGame().CreateGameData(), packagePath, control);

			ExportControlSnapshot snapshot = control.GetSnapshot();
			using (Assert.Multiple())
			{
				await Assert.That(UnityPackageArchive.Read(File.ReadAllBytes(packagePath)).FindByPathname(TestGame.VariantPathname)).IsNotNull();
				await Assert.That(snapshot.Phase).IsEqualTo("Packing the Unity package");
				await Assert.That(snapshot.Total).IsEqualTo(result.Entries.Count);
				await Assert.That(snapshot.Current).IsEqualTo(result.Entries.Count);
			}
		}
		finally
		{
			Directory.Delete(root, true);
		}
	}

	[Test]
	public async Task PackagesToInstallLeaveOutTheBuiltInModules()
	{
		VirtualFileSystem fileSystem = new();
		fileSystem.Directory.Create("/project/Packages");
		fileSystem.File.WriteAllText("/project/Packages/manifest.json", """
			{
			  "dependencies": {
			    "com.unity.textmeshpro": "3.0.6",
			    "com.unity.modules.ui": "1.0.0",
			    "com.unity.inputsystem": "1.7.0"
			  }
			}
			""");

		IReadOnlyList<string> packages = UnityPackageExporter.GetPackagesToInstall(fileSystem, "/project");

		await Assert.That(packages).IsEquivalentTo(["com.unity.inputsystem@1.7.0", "com.unity.textmeshpro@3.0.6"], CollectionOrdering.Matching);
	}

	[Test]
	public async Task PackagesToInstallAreEmptyWithoutAManifest()
	{
		VirtualFileSystem fileSystem = new();
		fileSystem.Directory.Create("/project/Packages");

		await Assert.That(UnityPackageExporter.GetPackagesToInstall(fileSystem, "/project")).IsEmpty();
	}

	[Test]
	public async Task PackagesToInstallAreEmptyForAnUnreadableManifest()
	{
		VirtualFileSystem fileSystem = new();
		fileSystem.Directory.Create("/project/Packages");
		fileSystem.File.WriteAllText("/project/Packages/manifest.json", "not json");

		await Assert.That(UnityPackageExporter.GetPackagesToInstall(fileSystem, "/project")).IsEmpty();
	}

	private static string CreateTemporaryDirectory(string name)
	{
		string path = Path.Combine(Path.GetTempPath(), "AssetRipperTests", $"{name}_{Guid.NewGuid():N}");
		Directory.CreateDirectory(path);
		return path;
	}

	/// <summary>
	/// Records where the project was staged and whether its Assets folder existed during the export.
	/// </summary>
	private class RecordingExportHandler : ExportHandler
	{
		public string? ExportRootPath { get; private set; }

		public bool StagedAssetsExisted { get; private set; }

		public RecordingExportHandler() : base(new FullConfiguration())
		{
		}

		protected override IEnumerable<IPostExporter> GetPostExporters()
		{
			foreach (IPostExporter postExporter in base.GetPostExporters())
			{
				yield return postExporter;
			}
			yield return new RecordingPostExporter(this);
		}

		protected virtual void OnStaged()
		{
		}

		private sealed class RecordingPostExporter(RecordingExportHandler owner) : IPostExporter
		{
			public void DoPostExport(GameData gameData, FullConfiguration settings, FileSystem fileSystem)
			{
				owner.ExportRootPath = settings.ExportRootPath;
				owner.StagedAssetsExisted = fileSystem.Directory.Exists(settings.AssetsPath);
				owner.OnStaged();
			}
		}
	}

	/// <summary>
	/// Removes the staged Assets folder, so that packing fails after the temporary package file was created.
	/// </summary>
	private sealed class AssetsRemovingExportHandler : RecordingExportHandler
	{
		protected override void OnStaged()
		{
			Directory.Delete(Path.Join(ExportRootPath, "ExportedProject", "Assets"), true);
		}
	}

	/// <summary>
	/// Runs out of disk space after the project has been staged. Unlike most other failures, that ends the whole export.
	/// </summary>
	private sealed class FailingExportHandler : RecordingExportHandler
	{
		private const int WindowsDiskFull = unchecked((int)0x80070070);

		protected override void OnStaged()
		{
			throw new IOException("Simulated full disk.", WindowsDiskFull);
		}
	}
}
