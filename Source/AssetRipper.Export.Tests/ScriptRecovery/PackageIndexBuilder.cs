using AssetRipper.Export.UnityProjects.ScriptRecovery.Packages;

namespace AssetRipper.Export.Tests.ScriptRecovery;

/// <summary>
/// Collects the package versions of the embedded package script index.
/// </summary>
/// <remarks>
/// The index covers the packages of <see cref="KnownPackageCatalog"/> and, transitively, every package they depend on.
/// The planner only restores a package when it knows what the package's dependencies define, so a dependency that the
/// index does not describe keeps the package from being restored whenever the game exports one of its assemblies.
/// <para>
/// A regenerated index keeps the versions of the previous index that this machine cannot read again, such as the built-in
/// packages of editors that are no longer installed, so regenerating never loses coverage. Versions it can read again are
/// taken from the package files, which are authoritative.
/// </para>
/// </remarks>
internal static class PackageIndexBuilder
{
	private static readonly Comparer<string> VersionComparer = Comparer<string>.Create(PackageScriptIndex.ComparePackageVersions);

	/// <summary>
	/// Reads every locally available version of the given packages and of the packages they depend on, directly or indirectly.
	/// </summary>
	/// <param name="packageNames">The packages to start from.</param>
	/// <param name="findFolders">Gets the folders and archives of every local version of a package.</param>
	/// <param name="scanFolder">Reads a package folder or archive, or returns null if it is not a package.</param>
	/// <param name="registryVersions">The versions that were read from a source other than the built-in packages of an editor.</param>
	/// <returns>One set per distinct content, in index order.</returns>
	public static List<PackageScriptSet> Scan(
		IEnumerable<string> packageNames,
		Func<string, IEnumerable<string>> findFolders,
		Func<string, PackageScriptSet?> scanFolder,
		out HashSet<(string Name, string Version)> registryVersions)
	{
		List<PackageScriptSet> sets = [];
		registryVersions = [];
		HashSet<string> visited = new(StringComparer.Ordinal);
		Queue<string> pending = new(packageNames.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal));
		while (pending.Count > 0)
		{
			string package = pending.Dequeue();
			if (!visited.Add(package))
			{
				continue;
			}
			foreach (string folder in findFolders(package))
			{
				PackageScriptSet? set = scanFolder(folder);
				if (set is null || set.Name != package)
				{
					continue;
				}
				if (set.Editors is not { Count: > 0 })
				{
					registryVersions.Add((set.Name, set.Version));
				}
				set.Source = "";
				AddDistinct(sets, set);
				// Engine modules are not among the scanned dependencies, because they are always available.
				foreach (string dependency in (set.Dependencies?.Keys ?? Enumerable.Empty<string>()).Order(StringComparer.Ordinal))
				{
					if (!visited.Contains(dependency))
					{
						pending.Enqueue(dependency);
					}
				}
			}
		}
		Sort(sets);
		return sets;
	}

	/// <summary>
	/// Adds a set, or adds its editors to a set with the same content (see <see cref="HasSameContent"/>).
	/// </summary>
	/// <remarks>
	/// Editors of different Unity versions bundle the same package version; each distinct content is kept once,
	/// with every editor that bundles it.
	/// </remarks>
	public static void AddDistinct(List<PackageScriptSet> sets, PackageScriptSet set)
	{
		PackageScriptSet? same = sets.FirstOrDefault(s => HasSameContent(s, set));
		if (same is null)
		{
			sets.Add(set);
		}
		else
		{
			AddEditors(same, set.Editors);
		}
	}

	/// <summary>
	/// Adds the versions of the previous index that were not read again.
	/// </summary>
	/// <param name="sets">The versions read from this machine. They take precedence.</param>
	/// <param name="registryVersions">The versions that were read again from a source other than the built-in packages of an editor.</param>
	/// <param name="previous">The versions of the previous index.</param>
	/// <param name="installedEditors">The editors installed on this machine, whose built-in packages were read again.</param>
	/// <returns>The number of previous versions that were kept because this machine does not have them.</returns>
	/// <remarks>
	/// A previous version with the same content as a version read again only adds its editors. Otherwise it is dropped when
	/// it was read again from the same kind of source: a version that no editor bundles when that version was read again
	/// from a registry copy, and a bundled version when every editor that bundled it is installed.
	/// <para>
	/// A kept version keeps only the precompiled assemblies that a version read again also lists, when any version of the
	/// package was read again: the scanner leaves out assemblies that no build can contain, and a previous index may not have.
	/// </para>
	/// </remarks>
	public static int MergePrevious(
		List<PackageScriptSet> sets,
		IReadOnlySet<(string Name, string Version)> registryVersions,
		IEnumerable<PackageScriptSet> previous,
		IReadOnlySet<string> installedEditors)
	{
		Dictionary<string, HashSet<string>> precompiledByPackage = new(StringComparer.Ordinal);
		foreach (PackageScriptSet set in sets)
		{
			if (!precompiledByPackage.TryGetValue(set.Name, out HashSet<string>? names))
			{
				names = new(StringComparer.Ordinal);
				precompiledByPackage.Add(set.Name, names);
			}
			names.UnionWith(set.PrecompiledAssemblies ?? []);
		}
		List<PackageScriptSet> kept = [];
		foreach (PackageScriptSet old in previous)
		{
			List<string> remainingEditors = (old.Editors ?? []).Where(e => !installedEditors.Contains(e)).ToList();
			PackageScriptSet? same = sets.FirstOrDefault(s => HasSameContent(s, old));
			if (same is not null)
			{
				AddEditors(same, remainingEditors);
				continue;
			}
			bool bundled = old.Editors is { Count: > 0 };
			if (bundled ? remainingEditors.Count == 0 : registryVersions.Contains((old.Name, old.Version)))
			{
				continue;
			}
			old.Editors = bundled ? remainingEditors : null;
			old.Source = "";
			if (precompiledByPackage.TryGetValue(old.Name, out HashSet<string>? precompiled) && old.PrecompiledAssemblies is not null)
			{
				List<string> runtime = old.PrecompiledAssemblies.Where(precompiled.Contains).ToList();
				old.PrecompiledAssemblies = runtime.Count > 0 ? runtime : null;
			}
			kept.Add(old);
		}
		sets.AddRange(kept);
		Sort(sets);
		return kept.Count;
	}

	/// <summary>
	/// Combines the package manifests of the installed editors with those of the previous index.
	/// </summary>
	/// <remarks>
	/// The manifests of installed editors replace their previous copies; the previous manifests of other editors are kept.
	/// </remarks>
	/// <returns>The manifests by editor version, then by package name, both in ordinal order.</returns>
	public static Dictionary<string, Dictionary<string, EditorPackageInfo>> MergeEditorManifests(
		IReadOnlyDictionary<string, Dictionary<string, EditorPackageInfo>> installed,
		IReadOnlyDictionary<string, Dictionary<string, EditorPackageInfo>>? previous)
	{
		Dictionary<string, Dictionary<string, EditorPackageInfo>> combined = new(StringComparer.Ordinal);
		foreach ((string editor, Dictionary<string, EditorPackageInfo> packages) in previous ?? new Dictionary<string, Dictionary<string, EditorPackageInfo>>())
		{
			combined[editor] = packages;
		}
		foreach ((string editor, Dictionary<string, EditorPackageInfo> packages) in installed)
		{
			combined[editor] = packages;
		}
		return combined
			.OrderBy(p => p.Key, StringComparer.Ordinal)
			.ToDictionary(p => p.Key, p => p.Value.OrderBy(q => q.Key, StringComparer.Ordinal).ToDictionary());
	}

	/// <summary>
	/// Orders sets by package name, then version, then the first editor that bundles them.
	/// </summary>
	/// <remarks>
	/// The order is stable, so sets that compare equal keep the order in which they were read.
	/// </remarks>
	public static void Sort(List<PackageScriptSet> sets)
	{
		List<PackageScriptSet> ordered = sets
			.OrderBy(s => s.Name, StringComparer.Ordinal)
			.ThenBy(s => s.Version, VersionComparer)
			.ThenBy(s => s.Editors?.FirstOrDefault() ?? "", StringComparer.Ordinal)
			.ToList();
		sets.Clear();
		sets.AddRange(ordered);
	}

	private static void AddEditors(PackageScriptSet set, IEnumerable<string>? editors)
	{
		List<string> added = editors?.ToList() ?? [];
		if (added.Count == 0)
		{
			return;
		}
		set.Editors = (set.Editors ?? []).Union(added, StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
	}

	/// <summary>
	/// Whether two sets describe the same package content: the same scripts, assemblies, minimum Unity version and dependencies.
	/// </summary>
	/// <remarks>
	/// Precompiled assemblies are not compared, because a previous index may list assemblies that the scanner now leaves out.
	/// Dependencies are compared, because editors of different Unity versions can bundle the same scripts with different requirements.
	/// </remarks>
	private static bool HasSameContent(PackageScriptSet a, PackageScriptSet b)
	{
		return a.Name == b.Name
			&& a.Version == b.Version
			&& a.Unity == b.Unity
			&& a.Assemblies.SequenceEqual(b.Assemblies, StringComparer.Ordinal)
			&& SameDependencies(a.Dependencies, b.Dependencies)
			&& a.Scripts.Count == b.Scripts.Count
			&& a.Scripts.Zip(b.Scripts).All(pair => pair.First.SequenceEqual(pair.Second, StringComparer.Ordinal));
	}

	private static bool SameDependencies(Dictionary<string, string>? a, Dictionary<string, string>? b)
	{
		if (a is null || b is null)
		{
			return (a?.Count ?? 0) == (b?.Count ?? 0);
		}
		return a.Count == b.Count && a.All(pair => b.TryGetValue(pair.Key, out string? version) && version == pair.Value);
	}
}
