using AssetRipper.Export.UnityProjects.UnityPackages;
using System.Formats.Tar;
using System.IO.Compression;
using System.Text;
using TUnit.Assertions.Enums;

namespace AssetRipper.Export.Tests.UnityPackages;

internal class UnityPackageWriterTests
{
	private const string TextureGuid = "0123456789abcdef0123456789abcdef";
	private const string FolderGuid = "11111111111111111111111111111111";
	private const string MaterialGuid = "22222222222222222222222222222222";
	private const string SubfolderGuid = "33333333333333333333333333333333";

	private static readonly byte[] BinaryContent = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0xFF, 0x10, 0x80, 0x0A, 0x0D];

	private static TestProject CreateProject()
	{
		TestProject project = new();
		project.AddFolder("Assets/Textures", FolderGuid);
		project.AddFile("Assets/Textures/a.png", BinaryContent, TextureGuid);
		project.AddFolder("Assets/Textures/Sub", SubfolderGuid);
		project.AddFile("Assets/Textures/Sub/m.mat", "%YAML 1.1\nMaterial:\n  m_Name: m\n", MaterialGuid);
		return project;
	}

	[Test]
	public async Task PackageHasOneGuidDirectoryPerAssetAndFolder()
	{
		UnityPackageArchive archive = UnityPackageArchive.Read(CreateProject().Pack());

		string[] expected =
		[
			$"{FolderGuid}/", $"{FolderGuid}/asset.meta", $"{FolderGuid}/pathname",
			$"{SubfolderGuid}/", $"{SubfolderGuid}/asset.meta", $"{SubfolderGuid}/pathname",
			$"{MaterialGuid}/", $"{MaterialGuid}/asset", $"{MaterialGuid}/asset.meta", $"{MaterialGuid}/pathname",
			$"{TextureGuid}/", $"{TextureGuid}/asset", $"{TextureGuid}/asset.meta", $"{TextureGuid}/pathname",
		];
		await Assert.That(archive.Entries.Select(e => e.Name)).IsEquivalentTo(expected, CollectionOrdering.Matching)
			.Because("entries are sorted by pathname, so each folder comes before its contents");
	}

	[Test]
	public async Task PathnameHoldsTheProjectRelativePathInUtf8WithForwardSlashes()
	{
		UnityPackageArchive archive = UnityPackageArchive.Read(CreateProject().Pack());

		byte[]? pathname = archive.Entries.Single(e => e.Name == $"{MaterialGuid}/pathname").Data;
		await Assert.That(pathname).IsNotNull();
		await Assert.That(pathname!.SequenceEqual(Encoding.UTF8.GetBytes("Assets/Textures/Sub/m.mat"))).IsTrue()
			.Because("the pathname has no BOM, no trailing newline and only forward slashes");
	}

	[Test]
	public async Task AssetAndMetaBytesAreCopiedUnchanged()
	{
		TestProject project = new();
		project.AddFile("Assets/a.png", BinaryContent, null);
		// A BOM and CRLF line endings must survive untouched, and the GUID must still be found.
		byte[] meta = [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes($"fileFormatVersion: 2\r\nguid: {TextureGuid}\r\nTextureImporter:\r\n  mipmaps: 1\r\n")];
		project.AddMeta("Assets/a.png", meta);

		UnityPackageArchive archive = UnityPackageArchive.Read(project.Pack());

		PackagedItem item = archive.Items[TextureGuid];
		using (Assert.Multiple())
		{
			await Assert.That(item.Asset!.SequenceEqual(BinaryContent)).IsTrue();
			await Assert.That(item.Meta!.SequenceEqual(meta)).IsTrue();
			await Assert.That(item.Pathname).IsEqualTo("Assets/a.png");
		}
	}

	[Test]
	public async Task FoldersAreStoredWithMetaAndPathnameButNoAsset()
	{
		TestProject project = CreateProject();
		UnityPackageArchive archive = UnityPackageArchive.Read(project.Pack(out UnityPackageWriteResult result));

		PackagedItem folder = archive.Items[FolderGuid];
		using (Assert.Multiple())
		{
			await Assert.That(folder.Asset).IsNull();
			await Assert.That(folder.Pathname).IsEqualTo("Assets/Textures");
			await Assert.That(folder.Meta!.SequenceEqual(project.FileSystem.File.ReadAllBytes(project.PathOf("Assets/Textures.meta")))).IsTrue();
			await Assert.That(result.FolderCount).IsEqualTo(2);
			await Assert.That(result.AssetCount).IsEqualTo(2);
		}
	}

	[Test]
	public async Task FoldersWithoutMetaAreLeftForUnityToCreate()
	{
		TestProject project = new();
		project.AddFolder("Assets/NoMeta/Deeper", null);
		project.AddFile("Assets/NoMeta/Deeper/x.txt", "x", TextureGuid);

		UnityPackageArchive archive = UnityPackageArchive.Read(project.Pack(out UnityPackageWriteResult result));

		using (Assert.Multiple())
		{
			await Assert.That(archive.Items.Keys).IsEquivalentTo([TextureGuid]);
			await Assert.That(archive.Items[TextureGuid].Pathname).IsEqualTo("Assets/NoMeta/Deeper/x.txt");
			await Assert.That(result.Skipped).IsEquivalentTo(
			[
				new UnityPackageSkippedItem("Assets/NoMeta", UnityPackageSkipReason.FolderWithoutMeta),
				new UnityPackageSkippedItem("Assets/NoMeta/Deeper", UnityPackageSkipReason.FolderWithoutMeta),
			]);
		}
	}

	[Test]
	public async Task ArchiveIsAGzipCompressedUstarArchiveWithFixedMetadata()
	{
		byte[] package = CreateProject().Pack();
		UnityPackageArchive archive = UnityPackageArchive.Read(package);

		using (Assert.Multiple())
		{
			await Assert.That(package[0]).IsEqualTo((byte)0x1F);
			await Assert.That(package[1]).IsEqualTo((byte)0x8B);
			foreach (ArchiveEntry entry in archive.Entries)
			{
				bool isDirectory = entry.Type == TarEntryType.Directory;
				await Assert.That(entry.Format).IsEqualTo(TarEntryFormat.Ustar);
				await Assert.That(isDirectory || entry.Type == TarEntryType.RegularFile).IsTrue().Because(entry.Name);
				await Assert.That(entry.Name.EndsWith('/')).IsEqualTo(isDirectory);
				await Assert.That(entry.Name.Contains('\\')).IsFalse();
				await Assert.That(entry.ModificationTime).IsEqualTo(DateTimeOffset.UnixEpoch);
				await Assert.That(entry.Uid).IsEqualTo(0);
				await Assert.That(entry.Gid).IsEqualTo(0);
				await Assert.That(entry.Mode).IsEqualTo(isDirectory ? (UnixFileMode)0b111_101_101 : (UnixFileMode)0b110_100_100);
			}
			foreach (string guid in archive.Items.Keys)
			{
				await Assert.That(guid.Length == 32 && guid.All(char.IsAsciiHexDigitLower)).IsTrue().Because(guid);
			}
		}
	}

	[Test]
	public async Task OutputIsDeterministic()
	{
		TestProject reversed = new();
		reversed.AddFile("Assets/Textures/Sub/m.mat", "%YAML 1.1\nMaterial:\n  m_Name: m\n", MaterialGuid);
		reversed.AddFolder("Assets/Textures/Sub", SubfolderGuid);
		reversed.AddFile("Assets/Textures/a.png", BinaryContent, TextureGuid);
		reversed.AddFolder("Assets/Textures", FolderGuid);

		byte[] first = CreateProject().Pack();
		byte[] second = CreateProject().Pack();
		byte[] third = reversed.Pack();

		using (Assert.Multiple())
		{
			await Assert.That(first.SequenceEqual(second)).IsTrue();
			await Assert.That(first.SequenceEqual(third)).IsTrue().Because("the creation order of files must not matter");
		}
	}

	[Test]
	public async Task FileWithoutMetaGetsAGuidDerivedFromItsPath()
	{
		TestProject project = CreateProject();
		project.AddFile("Assets/Textures/loose.bytes", "no meta", null);

		UnityPackageArchive archive = UnityPackageArchive.Read(project.Pack(out UnityPackageWriteResult result));
		string expectedGuid = UnityPackageWriter.DeriveGuid("Assets/Textures/loose.bytes");
		PackagedItem? item = archive.FindByPathname("Assets/Textures/loose.bytes");

		await Assert.That(item).IsNotNull();
		using (Assert.Multiple())
		{
			await Assert.That(archive.Items.Keys).IsEquivalentTo([FolderGuid, SubfolderGuid, MaterialGuid, TextureGuid, expectedGuid])
				.Because("files with a .meta file keep its GUID and the loose file gets the derived one");
			await Assert.That(expectedGuid).Matches("^[0-9a-f]{32}$");
			await Assert.That(Encoding.UTF8.GetString(item!.Meta!)).IsEqualTo($"fileFormatVersion: 2\nguid: {expectedGuid}\n");
			await Assert.That(Encoding.UTF8.GetString(item.Asset!)).IsEqualTo("no meta");
			await Assert.That(result.GeneratedMeta).IsEquivalentTo(["Assets/Textures/loose.bytes"]);
			await Assert.That(result.Skipped).IsEmpty();
		}
	}

	[Test]
	public async Task DerivedGuidsAreStableAndDifferPerPath()
	{
		string first = UnityPackageWriter.DeriveGuid("Assets/Scripts/IDamageable.cs");
		using (Assert.Multiple())
		{
			await Assert.That(UnityPackageWriter.DeriveGuid("Assets/Scripts/IDamageable.cs")).IsEqualTo(first);
			await Assert.That(UnityPackageWriter.DeriveGuid("Assets/Scripts/IDamageable2.cs")).IsNotEqualTo(first);
			await Assert.That(UnityPackageWriter.DeriveGuid("Assets/scripts/IDamageable.cs")).IsNotEqualTo(first)
				.Because("Unity paths are case sensitive inside a package");
		}
	}

	[Test]
	public async Task RealGuidWinsOverACollidingDerivedGuid()
	{
		TestProject project = CreateProject();
		string derived = UnityPackageWriter.DeriveGuid("Assets/Textures/loose.bytes");
		project.AddFile("Assets/Textures/zzz.bytes", "has meta", derived);
		project.AddFile("Assets/Textures/loose.bytes", "no meta", null);

		UnityPackageArchive archive = UnityPackageArchive.Read(project.Pack(out UnityPackageWriteResult result));

		using (Assert.Multiple())
		{
			await Assert.That(archive.Items[derived].Pathname).IsEqualTo("Assets/Textures/zzz.bytes");
			await Assert.That(archive.FindByPathname("Assets/Textures/loose.bytes")).IsNull();
			await Assert.That(result.Skipped).IsEquivalentTo([new UnityPackageSkippedItem("Assets/Textures/loose.bytes", UnityPackageSkipReason.DuplicateGuid)]);
		}
	}

	[Test]
	[Arguments("fileFormatVersion: 2\nDefaultImporter: {}\n")]
	[Arguments("fileFormatVersion: 2\nguid: 0123456789abcdef\n")]
	[Arguments("fileFormatVersion: 2\nguid: 0123456789abcdef0123456789abcdeg\n")]
	[Arguments("fileFormatVersion: 2\nguid: 00000000000000000000000000000000\n")]
	[Arguments("fileFormatVersion: 2\nDefaultImporter:\n  guid: 0123456789abcdef0123456789abcdef\n")]
	public async Task MetaWithoutAValidGuidIsSkipped(string meta)
	{
		TestProject project = new();
		project.AddFile("Assets/broken.txt", "content", null);
		project.AddMeta("Assets/broken.txt", meta);

		UnityPackageArchive archive = UnityPackageArchive.Read(project.Pack(out UnityPackageWriteResult result));

		using (Assert.Multiple())
		{
			await Assert.That(archive.Entries).IsEmpty();
			await Assert.That(result.Skipped).IsEquivalentTo([new UnityPackageSkippedItem("Assets/broken.txt", UnityPackageSkipReason.UnreadableGuid)]);
		}
	}

	[Test]
	public async Task MetaWithoutAFileIsReportedAsOrphan()
	{
		TestProject project = CreateProject();
		project.AddMeta("Assets/Textures/gone.png", TestProject.MetaText("44444444444444444444444444444444", false));

		UnityPackageArchive archive = UnityPackageArchive.Read(project.Pack(out UnityPackageWriteResult result));

		using (Assert.Multiple())
		{
			await Assert.That(archive.Items.ContainsKey("44444444444444444444444444444444")).IsFalse();
			await Assert.That(result.Skipped).IsEquivalentTo([new UnityPackageSkippedItem("Assets/Textures/gone.png.meta", UnityPackageSkipReason.OrphanMeta)]);
		}
	}

	[Test]
	public async Task DuplicateGuidKeepsOnlyTheFirstPath()
	{
		TestProject project = new();
		project.AddFile("Assets/b.txt", "second", TextureGuid);
		project.AddFile("Assets/a.txt", "first", TextureGuid);

		UnityPackageArchive archive = UnityPackageArchive.Read(project.Pack(out UnityPackageWriteResult result));

		using (Assert.Multiple())
		{
			await Assert.That(archive.Items.Count).IsEqualTo(1);
			await Assert.That(archive.Items[TextureGuid].Pathname).IsEqualTo("Assets/a.txt");
			await Assert.That(archive.Entries.Count(e => e.Name == $"{TextureGuid}/asset")).IsEqualTo(1);
			await Assert.That(result.Skipped).IsEquivalentTo([new UnityPackageSkippedItem("Assets/b.txt", UnityPackageSkipReason.DuplicateGuid)]);
		}
	}

	[Test]
	public async Task OnlyTheAssetsFolderIsPackaged()
	{
		TestProject project = CreateProject();
		project.AddFile("ProjectSettings/ProjectVersion.txt", "m_EditorVersion: 2022.3.62f3\n", "55555555555555555555555555555555");
		project.AddFile("Packages/manifest.json", "{}", "66666666666666666666666666666666");
		project.AddFile("AssetsBackup/old.txt", "old", "77777777777777777777777777777777");
		project.AddFile("readme.txt", "root", "88888888888888888888888888888888");
		project.AddMeta("Assets", TestProject.MetaText("99999999999999999999999999999999", true));

		UnityPackageArchive archive = UnityPackageArchive.Read(project.Pack(out UnityPackageWriteResult result));

		using (Assert.Multiple())
		{
			await Assert.That(archive.Items.Keys).IsEquivalentTo([FolderGuid, SubfolderGuid, MaterialGuid, TextureGuid]);
			await Assert.That(archive.Items.Values.All(item => item.Pathname!.StartsWith("Assets/", StringComparison.Ordinal))).IsTrue();
			await Assert.That(result.Skipped).IsEmpty();
		}
	}

	[Test]
	public async Task NestedFoldersAndUnicodeOrSpacedNamesArePreserved()
	{
		const string FolderPath = "Assets/Ärt Assets/Sub Folder/深い";
		const string FilePath = FolderPath + "/naïve file ü (1).txt";
		TestProject project = new();
		project.AddFolder("Assets/Ärt Assets", FolderGuid);
		project.AddFolder("Assets/Ärt Assets/Sub Folder", SubfolderGuid);
		project.AddFolder(FolderPath, MaterialGuid);
		project.AddFile(FilePath, "text", TextureGuid);

		UnityPackageArchive archive = UnityPackageArchive.Read(project.Pack());

		using (Assert.Multiple())
		{
			await Assert.That(archive.Items[FolderGuid].Pathname).IsEqualTo("Assets/Ärt Assets");
			await Assert.That(archive.Items[SubfolderGuid].Pathname).IsEqualTo("Assets/Ärt Assets/Sub Folder");
			await Assert.That(archive.Items[MaterialGuid].Pathname).IsEqualTo(FolderPath);
			await Assert.That(archive.Items[TextureGuid].Pathname).IsEqualTo(FilePath);
			byte[]? pathname = archive.Entries.Single(e => e.Name == $"{TextureGuid}/pathname").Data;
			await Assert.That(pathname!.SequenceEqual(Encoding.UTF8.GetBytes(FilePath))).IsTrue();
		}
	}

	[Test]
	public async Task ProjectWithoutAnAssetsFolderIsRejected()
	{
		TestProject project = new();
		project.AddFile("ProjectSettings/ProjectVersion.txt", "m_EditorVersion: 2022.3.62f3\n", null);

		await Assert.That(() => project.Pack()).Throws<DirectoryNotFoundException>();
	}

	[Test]
	public async Task EmptyAssetsFolderGivesAValidEmptyArchive()
	{
		TestProject project = new();
		project.AddFolder("Assets", null);

		byte[] package = project.Pack(out UnityPackageWriteResult result);

		using MemoryStream input = new(package);
		using GZipStream gzip = new(input, CompressionMode.Decompress);
		using MemoryStream tar = new();
		gzip.CopyTo(tar);
		using (Assert.Multiple())
		{
			await Assert.That(result.Entries).IsEmpty();
			await Assert.That(UnityPackageArchive.Read(package).Entries).IsEmpty();
			await Assert.That(tar.Length).IsEqualTo(1024).Because("an empty tar archive is just the end-of-archive marker");
			await Assert.That(tar.ToArray().All(b => b == 0)).IsTrue();
		}
	}

	[Test]
	public async Task DestinationStreamStaysOpen()
	{
		TestProject project = CreateProject();
		using MemoryStream stream = new();

		UnityPackageWriter.Write(project.FileSystem, TestProject.Root, stream);

		await Assert.That(stream.CanWrite).IsTrue();
	}

	[Test]
	[Arguments("fileFormatVersion: 2\nguid: 0123456789ABCDEF0123456789ABCDEF\n", "0123456789abcdef0123456789abcdef")]
	[Arguments("fileFormatVersion: 2\nguid:   0123456789abcdef0123456789abcdef   \n", "0123456789abcdef0123456789abcdef")]
	[Arguments("guid: 22222222222222222222222222222222\nguid: 33333333333333333333333333333333\n", "22222222222222222222222222222222")]
	[Arguments("\uFEFFguid: 44444444444444444444444444444444\n", "44444444444444444444444444444444")]
	[Arguments("fileFormatVersion: 2\nImporter:\n  guid: 22222222222222222222222222222222\nguid: 33333333333333333333333333333333\n", "33333333333333333333333333333333")]
	public async Task ReadGuidReturnsTheFirstTopLevelGuidInLowercase(string meta, string expected)
	{
		await Assert.That(UnityPackageWriter.ReadGuid(Encoding.UTF8.GetBytes(meta))).IsEqualTo(expected);
	}
}
