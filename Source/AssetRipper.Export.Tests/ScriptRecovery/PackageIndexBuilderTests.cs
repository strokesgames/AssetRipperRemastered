using AssetRipper.Export.UnityProjects.ScriptRecovery.Packages;
using TUnit.Assertions.Enums;

namespace AssetRipper.Export.Tests.ScriptRecovery;

internal class PackageIndexBuilderTests
{
	private const string GuidA = "0123456789abcdef0123456789abcdef";
	private const string GuidB = "fedcba9876543210fedcba9876543210";

	private static PackageScriptSet Set(string name, string version, string guid, string[]? editors = null, params string[] dependencies)
	{
		PackageScriptSet set = new();
		set.Name = name;
		set.Version = version;
		set.Assemblies = [name];
		set.Scripts = [[name, name, "Script", guid]];
		set.Editors = editors?.ToList();
		set.Dependencies = dependencies.Length == 0 ? null : dependencies.ToDictionary(d => d, _ => "1.0.0", StringComparer.Ordinal);
		return set;
	}

	/// <summary>
	/// Scans a fake machine whose folders are named like the sets they hold.
	/// </summary>
	private static List<PackageScriptSet> Scan(IEnumerable<string> roots, out HashSet<(string Name, string Version)> registryVersions, params (string Folder, PackageScriptSet Set)[] folders)
	{
		return PackageIndexBuilder.Scan(
			roots,
			package => folders.Where(f => f.Folder.StartsWith(package + "@", StringComparison.Ordinal)).Select(f => f.Folder).ToList(),
			folder => folders.Single(f => f.Folder == folder).Set,
			out registryVersions);
	}

	private static string[] Names(IEnumerable<PackageScriptSet> sets)
	{
		return sets.Select(s => $"{s.Name}@{s.Version}[{string.Join(',', s.Editors ?? [])}]").ToArray();
	}

	[Test]
	public async Task ScanFollowsDependenciesTransitively()
	{
		List<PackageScriptSet> sets = Scan(["com.example.a"], out HashSet<(string Name, string Version)> registryVersions,
			("com.example.a@1", Set("com.example.a", "1.0.0", GuidA, null, "com.example.b")),
			("com.example.b@1", Set("com.example.b", "1.0.0", GuidA, null, "com.example.c")),
			("com.example.c@1", Set("com.example.c", "1.0.0", GuidA, null, "com.example.a", "com.example.missing")),
			("com.example.unrelated@1", Set("com.example.unrelated", "1.0.0", GuidA)));

		using (Assert.Multiple())
		{
			await Assert.That(Names(sets)).IsEquivalentTo(new[] { "com.example.a@1.0.0[]", "com.example.b@1.0.0[]", "com.example.c@1.0.0[]" }, CollectionOrdering.Matching);
			await Assert.That(registryVersions).Contains(("com.example.c", "1.0.0"));
		}
	}

	[Test]
	public async Task ScanKeepsEachContentOnceWithEveryEditorThatBundlesIt()
	{
		List<PackageScriptSet> sets = Scan(["com.example.a"], out HashSet<(string Name, string Version)> registryVersions,
			("com.example.a@bundled-new", Set("com.example.a", "2.0.0", GuidA, ["6000.0.79f1"])),
			("com.example.a@bundled-old", Set("com.example.a", "2.0.0", GuidA, ["6000.0.50f1"])),
			("com.example.a@bundled-other", Set("com.example.a", "2.0.0", GuidB, ["6000.1.0f1"])),
			// The same scripts with other requirements: the planner reads the requirements of the version it chooses.
			("com.example.a@bundled-requirements", Set("com.example.a", "2.0.0", GuidA, ["6000.0.80f1"], "com.example.b")),
			("com.example.a@cache", Set("com.example.a", "1.0.0", GuidA)),
			("com.example.a@wrong-name", Set("com.example.other", "1.0.0", GuidA)));

		using (Assert.Multiple())
		{
			await Assert.That(Names(sets)).IsEquivalentTo(new[]
			{
				"com.example.a@1.0.0[]",
				"com.example.a@2.0.0[6000.0.50f1,6000.0.79f1]",
				"com.example.a@2.0.0[6000.0.80f1]",
				"com.example.a@2.0.0[6000.1.0f1]",
			}, CollectionOrdering.Matching);
			await Assert.That(registryVersions).IsEquivalentTo(new[] { ("com.example.a", "1.0.0") });
		}
	}

	[Test]
	public async Task MergeKeepsVersionsThisMachineCannotReadAgain()
	{
		List<PackageScriptSet> sets =
		[
			Set("com.example.a", "2.0.0", GuidA),
			Set("com.example.b", "1.0.0", GuidA, ["6000.0.79f1"]),
			Set("com.example.b", "2.0.0", GuidA, ["6000.0.79f1"]),
			Set("com.example.c", "1.0.0", GuidA, ["6000.0.79f1"]),
		];
		HashSet<(string Name, string Version)> registryVersions = [("com.example.a", "2.0.0")];
		HashSet<string> installedEditors = new(StringComparer.Ordinal) { "6000.0.79f1" };
		PackageScriptSet[] previous =
		[
			// A registry version that is no longer in the cache.
			Set("com.example.a", "1.0.0", GuidA),
			// A registry version that was read again: the package files win.
			Set("com.example.a", "2.0.0", GuidB),
			// Bundled with an editor that is no longer installed.
			Set("com.example.b", "1.0.0", GuidB, ["6000.2.6f2"]),
			// Bundled with an installed editor, which was read again.
			Set("com.example.b", "1.0.0", GuidB, ["6000.0.79f1"]),
			// The same content, also bundled with an editor that is no longer installed.
			Set("com.example.b", "2.0.0", GuidA, ["6000.0.79f1", "6000.2.6f2"]),
			// Other content that two editors bundled; only the one that is no longer installed still stands for it.
			Set("com.example.c", "1.0.0", GuidB, ["6000.0.79f1", "6000.3.1f1"]),
		];

		int kept = PackageIndexBuilder.MergePrevious(sets, registryVersions, previous, installedEditors);

		using (Assert.Multiple())
		{
			await Assert.That(kept).IsEqualTo(3);
			await Assert.That(Names(sets)).IsEquivalentTo(new[]
			{
				"com.example.a@1.0.0[]",
				"com.example.a@2.0.0[]",
				"com.example.b@1.0.0[6000.0.79f1]",
				"com.example.b@1.0.0[6000.2.6f2]",
				"com.example.b@2.0.0[6000.0.79f1,6000.2.6f2]",
				"com.example.c@1.0.0[6000.0.79f1]",
				"com.example.c@1.0.0[6000.3.1f1]",
			}, CollectionOrdering.Matching);
			await Assert.That(sets.Single(s => s.Name == "com.example.a" && s.Version == "2.0.0").Scripts[0][3]).IsEqualTo(GuidA);
			await Assert.That(sets.Single(s => s.Name == "com.example.c" && s.Editors![0] == "6000.3.1f1").Scripts[0][3]).IsEqualTo(GuidB);
		}
	}

	[Test]
	public async Task KeptVersionsOnlyKeepPrecompiledAssembliesThatAVersionReadAgainLists()
	{
		PackageScriptSet collections = Set("com.example.collections", "2.5.7", GuidA);
		collections.PrecompiledAssemblies = ["Example.ILSupport"];
		List<PackageScriptSet> sets = [collections];
		PackageScriptSet oldCollections = Set("com.example.collections", "6.6.0", GuidB, ["6000.6.0f1"]);
		// An older scanner also recorded the test library of the package's test folder.
		oldCollections.PrecompiledAssemblies = ["Example.ILSupport", "System.IO.Hashing"];
		PackageScriptSet unread = Set("com.example.native", "1.0.0", GuidA);
		unread.PrecompiledAssemblies = ["Example.Native"];

		PackageIndexBuilder.MergePrevious(sets, new HashSet<(string Name, string Version)>(), [oldCollections, unread], new HashSet<string>(StringComparer.Ordinal));

		using (Assert.Multiple())
		{
			await Assert.That(sets.Single(s => s.Version == "6.6.0").PrecompiledAssemblies).IsEquivalentTo(new[] { "Example.ILSupport" });
			await Assert.That(sets.Single(s => s.Name == "com.example.native").PrecompiledAssemblies).IsEquivalentTo(new[] { "Example.Native" })
				.Because("no version of the package was read again, so nothing tells its assemblies apart");
		}
	}

	[Test]
	public async Task EditorManifestsOfInstalledEditorsReplaceTheirPreviousCopies()
	{
		EditorPackageInfo previousInfo = new();
		previousInfo.Version = "1.0.0";
		EditorPackageInfo installedInfo = new();
		installedInfo.Version = "1.0.1";
		Dictionary<string, Dictionary<string, EditorPackageInfo>> previous = new(StringComparer.Ordinal)
		{
			["6000.0.79f1"] = new(StringComparer.Ordinal) { ["com.example.a"] = previousInfo },
			["6000.2.6f2"] = new(StringComparer.Ordinal) { ["com.example.a"] = previousInfo },
		};
		Dictionary<string, Dictionary<string, EditorPackageInfo>> installed = new(StringComparer.Ordinal)
		{
			["6000.0.79f1"] = new(StringComparer.Ordinal) { ["com.example.b"] = installedInfo, ["com.example.a"] = installedInfo },
		};

		Dictionary<string, Dictionary<string, EditorPackageInfo>> merged = PackageIndexBuilder.MergeEditorManifests(installed, previous);

		using (Assert.Multiple())
		{
			await Assert.That(merged.Keys).IsEquivalentTo(new[] { "6000.0.79f1", "6000.2.6f2" }, CollectionOrdering.Matching);
			await Assert.That(merged["6000.0.79f1"].Keys).IsEquivalentTo(new[] { "com.example.a", "com.example.b" }, CollectionOrdering.Matching);
			await Assert.That(merged["6000.0.79f1"]["com.example.a"].Version).IsEqualTo("1.0.1");
			await Assert.That(merged["6000.2.6f2"]["com.example.a"].Version).IsEqualTo("1.0.0");
		}
	}
}
