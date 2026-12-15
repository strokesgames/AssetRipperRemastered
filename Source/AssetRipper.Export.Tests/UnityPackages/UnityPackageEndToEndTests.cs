using AssetRipper.Export.UnityProjects;
using AssetRipper.Export.UnityProjects.UnityPackages;
using AssetRipper.IO.Files;
using System.Text;

namespace AssetRipper.Export.Tests.UnityPackages;

/// <summary>
/// Exports a small in-memory game through the normal Unity project export and packs it, as the Unity package export does.
/// </summary>
internal class UnityPackageEndToEndTests
{
	private const string ExportRoot = "/export";
	private const string ProjectRoot = ExportRoot + "/ExportedProject";
	private const string AssetsRoot = ProjectRoot + "/Assets";

	/// <summary>
	/// GUIDs of Unity's built-in resources start with sixteen zeros. They are never part of a project.
	/// </summary>
	private const string BuiltInGuidPrefix = "0000000000000000";

	private static (VirtualFileSystem FileSystem, UnityPackageWriteResult Result, UnityPackageArchive Archive) ExportAndPack(TestGame game)
	{
		VirtualFileSystem fileSystem = new();
		new ExportHandler(new()).Export(game.CreateGameData(), ExportRoot, fileSystem);
		using MemoryStream stream = new();
		UnityPackageWriteResult result = UnityPackageWriter.Write(fileSystem, ProjectRoot, stream);
		return (fileSystem, result, UnityPackageArchive.Read(stream.ToArray()));
	}

	[Test]
	public async Task EveryExportedMetaGuidIsPackagedWithItsFileAndPath()
	{
		(VirtualFileSystem fileSystem, UnityPackageWriteResult result, UnityPackageArchive archive) = ExportAndPack(new TestGame());

		string[] metas = fileSystem.Directory.GetFiles(AssetsRoot, "*.meta", SearchOption.AllDirectories);
		await Assert.That(metas.Length).IsGreaterThanOrEqualTo(4).Because("the game has two materials, a mesh and a scriptable object");
		foreach (string meta in metas)
		{
			byte[] metaBytes = fileSystem.File.ReadAllBytes(meta);
			string target = meta[..^".meta".Length];
			string pathname = UnityPackageWriter.AssetsFolderName + target[AssetsRoot.Length..];
			string? guid = UnityPackageWriter.ReadGuid(metaBytes);

			await Assert.That(guid).IsNotNull().Because(pathname);
			await Assert.That(archive.Items.ContainsKey(guid!)).IsTrue().Because(pathname);
			PackagedItem item = archive.Items[guid!];
			await Assert.That(item.Pathname).IsEqualTo(pathname);
			await Assert.That(item.Meta!.SequenceEqual(metaBytes)).IsTrue().Because(pathname);
			await Assert.That(item.Asset!.SequenceEqual(fileSystem.File.ReadAllBytes(target))).IsTrue().Because(pathname);
		}
		using (Assert.Multiple())
		{
			await Assert.That(archive.Items.Count).IsEqualTo(metas.Length);
			await Assert.That(result.Skipped.Where(item => item.Reason != UnityPackageSkipReason.FolderWithoutMeta)).IsEmpty();
		}
	}

	[Test]
	public async Task ReferencesBetweenAssetsResolveInsideThePackage()
	{
		TestGame game = new();
		await Assert.That(game.Variant.Has_Parent_C21()).IsTrue().Because("the test needs material variants");

		(_, _, UnityPackageArchive archive) = ExportAndPack(game);

		string parentGuid = archive.GuidOf(TestGame.ParentPathname);
		PackagedItem? variant = archive.FindByPathname(TestGame.VariantPathname);
		await Assert.That(variant).IsNotNull();
		await Assert.That(Encoding.UTF8.GetString(variant!.Asset!)).Contains($"guid: {parentGuid}");

		HashSet<string> referenced = archive.GetReferencedGuids();
		await Assert.That(referenced).Contains(parentGuid);
		foreach (string guid in referenced.Where(guid => !guid.StartsWith(BuiltInGuidPrefix, StringComparison.Ordinal)))
		{
			await Assert.That(archive.Items.ContainsKey(guid)).IsTrue().Because($"the package must contain referenced GUID {guid}");
		}
	}
}
