using AssetRipper.Export.UnityProjects.ScriptRecovery.Packages;
using System.Text.Json;

namespace AssetRipper.Export.Tests.ScriptRecovery;

/// <summary>
/// Regenerates the embedded package script index from the Unity packages installed on this machine.
/// </summary>
/// <remarks>
/// Run explicitly with the environment variable ASSETRIPPER_PACKAGE_INDEX_OUTPUT set to the path of
/// Source/AssetRipper.Export.UnityProjects/ScriptRecovery/Packages/PackageScriptIndex.json.zst.
/// A path ending in .zst is compressed with <see cref="PackageScriptIndexCompression"/>; any other path gets plain JSON.
/// <para>
/// The index covers the catalog's packages and every package they depend on (see <see cref="PackageIndexBuilder"/>).
/// Package folders are found by <see cref="PackageLocations"/>; more folders, such as the Library/PackageCache folders of
/// Unity projects, can be added with ASSETRIPPER_UNITY_PACKAGE_PATHS. The index at the output path, or else the embedded
/// index, is read first, and the versions it has that this machine cannot read again are kept.
/// </para>
/// </remarks>
internal class PackageIndexGenerator
{
	[Test]
	[Explicit]
	public void GenerateEmbeddedPackageIndex()
	{
		string? output = Environment.GetEnvironmentVariable("ASSETRIPPER_PACKAGE_INDEX_OUTPUT");
		Skip.Unless(!string.IsNullOrEmpty(output), "Writes the embedded package index from local Unity packages. Set ASSETRIPPER_PACKAGE_INDEX_OUTPUT to the path to write.");

		PackageScriptIndexFile? previous = ReadPrevious(output!);
		List<PackageScriptSet> sets = PackageIndexBuilder.Scan(
			KnownPackageCatalog.AllPackageNames,
			PackageLocations.FindPackageFolders,
			PackageFolderScanner.Scan,
			out HashSet<(string Name, string Version)> registryVersions);
		int scanned = sets.Count;
		HashSet<string> installedEditors = new(PackageLocations.GetEditors().Select(e => e.Version), StringComparer.Ordinal);
		int kept = PackageIndexBuilder.MergePrevious(sets, registryVersions, previous?.Packages ?? [], installedEditors);

		HashSet<string> packageNames = new(sets.Select(s => s.Name), StringComparer.Ordinal);
		Dictionary<string, Dictionary<string, EditorPackageInfo>> editorManifests = PackageIndexBuilder.MergeEditorManifests(
			EditorPackageManifests.ReadInstalled(packageNames),
			previous?.EditorManifests);

		PackageScriptIndexFile file = new();
		file.Packages = sets;
		file.EditorManifests = editorManifests;
		using (FileStream stream = File.Create(output!))
		{
			if (IsCompressed(output!))
			{
				using Stream compressed = PackageScriptIndexCompression.CreateCompressionStream(stream);
				JsonSerializer.Serialize(compressed, file, PackageScriptIndexFileContext.Default.PackageScriptIndexFile);
			}
			else
			{
				JsonSerializer.Serialize(stream, file, PackageScriptIndexFileContext.Default.PackageScriptIndexFile);
			}
		}
		TestContext.Current?.Output.WriteLine($"Wrote {packageNames.Count} packages in {sets.Count} versions with {sets.Sum(s => s.Scripts.Count)} scripts "
			+ $"and {editorManifests.Count} editor manifests to {output}. {scanned} versions were read from this machine; "
			+ $"{kept} of the previous index's {previous?.Packages.Count ?? 0} versions were kept because this machine does not have them.");
	}

	/// <summary>
	/// Reads the index that is about to be replaced, or the embedded index if there is no file yet.
	/// </summary>
	private static PackageScriptIndexFile? ReadPrevious(string output)
	{
		if (!File.Exists(output))
		{
			return PackageScriptIndexCompression.ReadEmbedded();
		}
		using FileStream stream = File.OpenRead(output);
		return IsCompressed(output)
			? PackageScriptIndexCompression.Read(stream)
			: JsonSerializer.Deserialize(stream, PackageScriptIndexFileContext.Default.PackageScriptIndexFile);
	}

	private static bool IsCompressed(string path) => path.EndsWith(".zst", StringComparison.OrdinalIgnoreCase);
}

[System.Text.Json.Serialization.JsonSerializable(typeof(PackageScriptIndexFile))]
internal sealed partial class PackageScriptIndexFileContext : System.Text.Json.Serialization.JsonSerializerContext;
