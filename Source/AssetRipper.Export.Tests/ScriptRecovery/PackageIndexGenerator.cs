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
/// </remarks>
internal class PackageIndexGenerator
{
	[Test]
	[Explicit]
	public void GenerateEmbeddedPackageIndex()
	{
		string? output = Environment.GetEnvironmentVariable("ASSETRIPPER_PACKAGE_INDEX_OUTPUT");
		Skip.Unless(!string.IsNullOrEmpty(output), "Writes the embedded package index from local Unity packages. Set ASSETRIPPER_PACKAGE_INDEX_OUTPUT to the path to write.");

		List<PackageScriptSet> sets = [];
		foreach (string package in KnownPackageCatalog.AllPackageNames)
		{
			foreach (string folder in PackageLocations.FindPackageFolders(package))
			{
				PackageScriptSet? set = PackageFolderScanner.Scan(folder);
				if (set is null || set.Name != package)
				{
					continue;
				}
				// Editors of different Unity versions bundle the same package version; keep each distinct content once,
				// with every editor that bundles it.
				PackageScriptSet? same = sets.FirstOrDefault(s => s.Name == set.Name && s.Version == set.Version && s.Unity == set.Unity && SameScripts(s, set));
				if (same is not null)
				{
					if (set.Editors is not null)
					{
						same.Editors = (same.Editors ?? []).Union(set.Editors).Order(StringComparer.Ordinal).ToList();
					}
					continue;
				}
				set.Source = "";
				sets.Add(set);
			}
		}
		sets.Sort((a, b) =>
		{
			int comparison = string.CompareOrdinal(a.Name, b.Name);
			if (comparison != 0)
			{
				return comparison;
			}
			comparison = PackageScriptIndex.ComparePackageVersions(a.Version, b.Version);
			return comparison != 0 ? comparison : string.CompareOrdinal(a.Editors?.FirstOrDefault() ?? "", b.Editors?.FirstOrDefault() ?? "");
		});

		Dictionary<string, Dictionary<string, EditorPackageInfo>> editorManifests = [];
		foreach ((string editor, Dictionary<string, EditorPackageInfo> packages) in EditorPackageManifests.ReadInstalled(KnownPackageCatalog.AllPackageNames).OrderBy(p => p.Key, StringComparer.Ordinal))
		{
			editorManifests.Add(editor, packages.OrderBy(p => p.Key, StringComparer.Ordinal).ToDictionary());
		}

		PackageScriptIndexFile file = new() { Packages = sets, EditorManifests = editorManifests };
		using (FileStream stream = File.Create(output!))
		{
			if (output!.EndsWith(".zst", StringComparison.OrdinalIgnoreCase))
			{
				using Stream compressed = PackageScriptIndexCompression.CreateCompressionStream(stream);
				JsonSerializer.Serialize(compressed, file, PackageScriptIndexFileContext.Default.PackageScriptIndexFile);
			}
			else
			{
				JsonSerializer.Serialize(stream, file, PackageScriptIndexFileContext.Default.PackageScriptIndexFile);
			}
		}
		TestContext.Current?.Output.WriteLine($"Wrote {sets.Count} package versions with {sets.Sum(s => s.Scripts.Count)} scripts to {output}");
	}

	private static bool SameScripts(PackageScriptSet a, PackageScriptSet b)
	{
		return a.Scripts.Count == b.Scripts.Count
			&& a.Scripts.Zip(b.Scripts).All(pair => pair.First.SequenceEqual(pair.Second));
	}
}

[System.Text.Json.Serialization.JsonSerializable(typeof(PackageScriptIndexFile))]
internal sealed partial class PackageScriptIndexFileContext : System.Text.Json.Serialization.JsonSerializerContext;
