using AssetRipper.Import.Logging;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Packages;

/// <summary>
/// Decides which Unity packages to restore, which version to use, and where each package MonoScript points.
/// </summary>
/// <remarks>
/// A package is restored only when every MonoScript the game uses from its assemblies is found in one package version.
/// Otherwise the assemblies are exported as before and the unresolved scripts are reported, so nothing points to a guessed GUID.
/// <para>
/// Versions that cannot be what the game used are excluded first: versions that need a newer Unity version, versions older than
/// the game's editor release accepts, and versions older than another restored package requires.
/// Among the remaining versions that contain every used script, the version is chosen by this evidence, strongest first:
/// </para>
/// <list type="number">
/// <item>The version the package's assembly declares, for example the Input System's kAssemblyVersion.</item>
/// <item>For packages that ship with the editor, the copy bundled with the game's exact editor version.</item>
/// <item>The script fingerprint: builds contain a MonoScript for every script file of an included assembly,
/// so the version whose script files match the game's MonoScripts, if only one known version does.</item>
/// <item>Among the versions that match best: the copy bundled with the closest editor of the same major and minor version,
/// then the version the game's editor release recommends, then the closest older version, then the closest newer one.</item>
/// </list>
/// </remarks>
public static class PackageRestorationPlanner
{
	public readonly record struct ScriptIdentity(string Assembly, string Namespace, string Class);

	/// <param name="Mapped">Used scripts found in the set.</param>
	/// <param name="TypeNameOnly">Used scripts found only by namespace and class.</param>
	/// <param name="Missing">The game's scripts (used or not) that the set lacks or has in another assembly.</param>
	/// <param name="Extra">Scripts of the set, in the game's assemblies, that the game lacks.</param>
	/// <param name="InGameAssemblies">Scripts of the set in the game's assemblies.</param>
	private readonly record struct Candidate(PackageScriptSet Set, int Mapped, int TypeNameOnly, int Missing, int Extra, int InGameAssemblies);

	private readonly record struct VersionChoice(Candidate Candidate, PackageVersionEvidence Evidence, string Reason);

	/// <summary>
	/// A version the package must at least have, and why.
	/// </summary>
	private readonly record struct Minimum(string Version, string Reason);

	/// <param name="packageAssemblies">Assembly name to package name, for the game's package assemblies.</param>
	/// <param name="scripts">The game's MonoScripts that components and assets use, by assembly.</param>
	/// <param name="versionHints">Versions that the game's package assemblies declare, by package name.</param>
	/// <param name="allScripts">All of the game's MonoScripts, by assembly, used to compare versions. Defaults to <paramref name="scripts"/>.</param>
	/// <param name="editorRecommendations">What the game's editor release says about each package, by package name.</param>
	/// <param name="restoreUnusedPackages">
	/// Whether packages whose scripts no component uses are restored. Otherwise the game's own compiled assemblies of such packages,
	/// which match the game's API exactly, are exported as before, unless a restored package depends on the package.
	/// </param>
	/// <param name="absentAssemblies">
	/// Package assemblies that only the game's MonoScripts name. The game does not contain them, so nothing is exported for them:
	/// builds keep the MonoScripts of assemblies that Unity leaves out of the player, such as the Test Framework's UnityEngine.TestRunner.
	/// </param>
	/// <param name="unattributedAssemblies">
	/// Assemblies the game contains and exports as before, which no known package defines. A restored package must not depend on
	/// an unknown package that probably defines one of them, because the Package Manager would install a second copy.
	/// </param>
	public static PackageRestorationPlan Create(
		IReadOnlyDictionary<string, string> packageAssemblies,
		IReadOnlyDictionary<string, IReadOnlyCollection<ScriptIdentity>> scripts,
		UnityVersion unityVersion,
		PackageScriptIndex index,
		IReadOnlyDictionary<string, IReadOnlyCollection<string>>? versionHints = null,
		IReadOnlyDictionary<string, IReadOnlyCollection<ScriptIdentity>>? allScripts = null,
		IReadOnlyDictionary<string, EditorRecommendation>? editorRecommendations = null,
		bool restoreUnusedPackages = false,
		IReadOnlyCollection<string>? absentAssemblies = null,
		IReadOnlyCollection<string>? unattributedAssemblies = null)
	{
		HashSet<string> absent = new(absentAssemblies ?? [], StringComparer.Ordinal);
		Dictionary<string, PackageInput> inputs = new(StringComparer.Ordinal);
		foreach (IGrouping<string, string> package in packageAssemblies
			.GroupBy(pair => pair.Value, pair => pair.Key, StringComparer.Ordinal)
			.OrderBy(g => g.Key, StringComparer.Ordinal))
		{
			string[] assemblies = package.Order(StringComparer.Ordinal).ToArray();
			string[] present = assemblies.Where(a => !absent.Contains(a)).ToArray();
			List<ScriptIdentity> used = Collect(assemblies, scripts);
			List<ScriptIdentity> fingerprint = allScripts is null ? used : Collect(assemblies, allScripts).Union(used).ToList();
			IReadOnlyCollection<string> hints = versionHints is not null && versionHints.TryGetValue(package.Key, out IReadOnlyCollection<string>? h) ? h : [];
			EditorRecommendation? editor = editorRecommendations is not null && editorRecommendations.TryGetValue(package.Key, out EditorRecommendation e) ? e : null;
			inputs.Add(package.Key, new PackageInput(package.Key, assemblies, present, used, fingerprint, hints, editor));
		}

		Dictionary<string, (PackageDecision Decision, Dictionary<(string, string, string), UnityGuid> Guids)> results = new(StringComparer.Ordinal);
		foreach (PackageInput input in inputs.Values)
		{
			results[input.PackageName] = Decide(input, unityVersion, index, null, restoreUnusedPackages);
		}
		// Each package's own decision, to return to when the package that changed it is not restored after all.
		Dictionary<string, (PackageDecision Decision, Dictionary<(string, string, string), UnityGuid> Guids)> initial = new(results, StringComparer.Ordinal);

		// A package must not be older than what the other restored packages require.
		foreach (PackageInput input in inputs.Values)
		{
			PackageDecision decision = results[input.PackageName].Decision;
			if (!decision.Restored || decision.Version is null || GetRequirement(input.PackageName, results.Values.Select(r => r.Decision)) is not { } required)
			{
				continue;
			}
			if (PackageScriptIndex.ComparePackageVersions(decision.Version, required.Version) >= 0)
			{
				continue;
			}
			(PackageDecision retried, Dictionary<(string, string, string), UnityGuid> retriedGuids) = Decide(input, unityVersion, index, required, restoreUnusedPackages);
			if (retried.Restored && retried.Version is not null && PackageScriptIndex.ComparePackageVersions(retried.Version, required.Version) >= 0)
			{
				results[input.PackageName] = (retried, retriedGuids);
			}
			else
			{
				// Keep the script mapping, but let the Package Manager install the version the other package needs.
				PackageDecision unpinned = decision with
				{
					InManifest = false,
					Reason = decision.Reason + $" {required.Reason}, but no such version is known to contain the game's scripts, so the package is left to the Package Manager.",
				};
				results[input.PackageName] = (unpinned, results[input.PackageName].Guids);
			}
		}

		string[] unattributed = (unattributedAssemblies ?? []).Order(StringComparer.Ordinal).ToArray();
		for (int round = 0; round < 64; round++)
		{
			ResolveDependencies(results, index, absent, unattributed);
			if (!ReleaseUnneeded(results, initial, index))
			{
				break;
			}
		}

		Dictionary<(string, string, string), UnityGuid> guids = [];
		foreach ((PackageDecision decision, Dictionary<(string, string, string), UnityGuid> packageGuids) in results.Values)
		{
			if (!decision.Restored)
			{
				continue;
			}
			foreach ((var key, UnityGuid guid) in packageGuids)
			{
				guids[key] = guid;
			}
		}
		return new PackageRestorationPlan(results.Values.Select(r => r.Decision), guids);
	}

	/// <summary>
	/// The Package Manager installs the dependencies of restored packages, so the game must not export those assemblies as well:
	/// Unity would find two assemblies with the same name. A dependency whose scripts the game does not use is restored with the
	/// package that needs it. A dependency that could not be restored, because of scripts no known version has, keeps the
	/// dependent package from being restored, unless the game contains none of its assemblies, so that nothing of it is exported.
	/// </summary>
	private static void ResolveDependencies(Dictionary<string, (PackageDecision Decision, Dictionary<(string, string, string), UnityGuid> Guids)> results, PackageScriptIndex index, HashSet<string> absent, string[] unattributed)
	{
		for (int round = 0; round < 64; round++)
		{
			bool changed = false;
			foreach (string packageName in results.Keys.Order(StringComparer.Ordinal).ToList())
			{
				PackageDecision restored = results[packageName].Decision;
				if (!restored.Restored)
				{
					continue;
				}
				foreach (string dependency in GetDependencyClosure(restored, results, index))
				{
					if (!results.TryGetValue(dependency, out var entry))
					{
						// No assembly of the game is known to belong to it, but one that no known package defines may.
						if (FindUnattributedAssembly(dependency, unattributed) is { } assembly)
						{
							results[packageName] = (restored with
							{
								Restored = false,
								InManifest = false,
								Reason = $"Not restored: it depends on {dependency}, which the package index does not describe, and the game's assembly {assembly} probably belongs to it, so the project would have two copies of that assembly. {restored.Reason}",
							}, results[packageName].Guids);
							changed = true;
							break;
						}
						continue; // The game does not have it.
					}
					if (entry.Decision.Restored)
					{
						continue;
					}
					bool contained = entry.Decision.Assemblies.Any(a => !absent.Contains(a));
					// Promoting it is only safe when a known version defines all of the game's assemblies of the package.
					if (entry.Decision.ScriptCount == 0 && entry.Decision.Version is not null)
					{
						results[dependency] = (entry.Decision with
						{
							Restored = true,
							InManifest = false,
							Reason = contained
								? $"{packageName} depends on this package, so the Package Manager installs it and the game's copy of its assemblies is not exported."
								: $"{packageName} depends on this package, so the Package Manager installs it. The game contains none of its assemblies, only MonoScripts that name them.",
						}, entry.Guids);
					}
					else if (!contained)
					{
						// Nothing of the package is exported, so the copy the Package Manager installs conflicts with nothing.
						continue;
					}
					else
					{
						results[packageName] = (restored with
						{
							Restored = false,
							InManifest = false,
							Reason = $"Not restored: it depends on {dependency}, whose assemblies are exported because it could not be restored, so the project would have two copies of them. {restored.Reason}",
						}, results[packageName].Guids);
					}
					changed = true;
					break;
				}
			}
			if (!changed)
			{
				return;
			}
		}
	}

	/// <summary>
	/// A package restored only because another package needs it is left out of the manifest, and so is a package whose version
	/// another package decides. When no package in the manifest needs it any more, nothing would install it, and its assemblies
	/// would not be exported either, so it returns to its own decision.
	/// </summary>
	/// <returns>Whether any decision changed.</returns>
	private static bool ReleaseUnneeded(
		Dictionary<string, (PackageDecision Decision, Dictionary<(string, string, string), UnityGuid> Guids)> results,
		Dictionary<string, (PackageDecision Decision, Dictionary<(string, string, string), UnityGuid> Guids)> initial,
		PackageScriptIndex index)
	{
		HashSet<string> needed = new(StringComparer.Ordinal);
		foreach ((PackageDecision decision, _) in results.Values)
		{
			if (decision.Restored && decision.InManifest)
			{
				needed.UnionWith(GetDependencyClosure(decision, results, index));
			}
		}
		bool changed = false;
		foreach (string name in results.Keys.Order(StringComparer.Ordinal).ToList())
		{
			PackageDecision decision = results[name].Decision;
			if (!decision.Restored || decision.InManifest || needed.Contains(name))
			{
				continue;
			}
			var own = initial[name];
			results[name] = own.Decision.Restored && own.Decision.InManifest
				? own
				: (own.Decision with { Restored = false, InManifest = false }, own.Guids);
			changed = true;
		}
		return changed;
	}

	/// <summary>
	/// An assembly whose name contains every word of a package name, for example
	/// Unity.Rendering.LightTransport.Runtime for com.unity.rendering.light-transport.
	/// </summary>
	private static string? FindUnattributedAssembly(string packageName, string[] assemblies)
	{
		if (assemblies.Length == 0 || packageName.StartsWith("com.unity.modules.", StringComparison.Ordinal))
		{
			return null; // Engine modules are part of the engine.
		}
		HashSet<string> words = Words(packageName.StartsWith("com.unity.", StringComparison.Ordinal) ? packageName["com.unity.".Length..] : packageName);
		words.Remove("ext"); // com.unity.ext.nunit defines nunit.framework
		if (words.Count == 0)
		{
			return null;
		}
		return assemblies.FirstOrDefault(assembly => Words(assembly).IsSupersetOf(words));
	}

	/// <summary>
	/// The lowercase words of a name, split at dots, dashes, underscores and lower-to-upper case changes.
	/// </summary>
	private static HashSet<string> Words(string name)
	{
		HashSet<string> words = new(StringComparer.Ordinal);
		foreach (string part in name.Split(['.', '-', '_', ' '], StringSplitOptions.RemoveEmptyEntries))
		{
			int start = 0;
			for (int i = 1; i <= part.Length; i++)
			{
				if (i == part.Length || (char.IsUpper(part[i]) && char.IsLower(part[i - 1])))
				{
					words.Add(part[start..i].ToLowerInvariant());
					start = i;
				}
			}
		}
		return words;
	}

	/// <summary>
	/// The packages a package depends on, directly or through other packages, from the chosen versions' package.json files.
	/// </summary>
	private static List<string> GetDependencyClosure(PackageDecision package, Dictionary<string, (PackageDecision Decision, Dictionary<(string, string, string), UnityGuid> Guids)> results, PackageScriptIndex index)
	{
		List<string> closure = [];
		HashSet<string> seen = new(StringComparer.Ordinal) { package.PackageName };
		Queue<KeyValuePair<string, string>> pending = new(package.Dependencies.OrderBy(p => p.Key, StringComparer.Ordinal));
		while (pending.Count > 0 && closure.Count < 256)
		{
			(string name, string version) = pending.Dequeue();
			if (!seen.Add(name))
			{
				continue;
			}
			closure.Add(name);
			IReadOnlyDictionary<string, string>? dependencies = results.TryGetValue(name, out var entry) && entry.Decision.Restored && entry.Decision.Version is not null
				? entry.Decision.Dependencies
				: FindVersion(index, name, version)?.Dependencies;
			foreach (KeyValuePair<string, string> next in (dependencies ?? new Dictionary<string, string>()).OrderBy(p => p.Key, StringComparer.Ordinal))
			{
				pending.Enqueue(next);
			}
		}
		return closure;
	}

	/// <summary>
	/// The known set of a package version, or of the closest newer known version.
	/// </summary>
	private static PackageScriptSet? FindVersion(PackageScriptIndex index, string name, string version)
	{
		IReadOnlyList<PackageScriptSet> versions = index.GetVersions(name);
		return versions.FirstOrDefault(s => s.Version == version)
			?? versions.FirstOrDefault(s => PackageScriptIndex.ComparePackageVersions(s.Version, version) > 0)
			?? (versions.Count > 0 ? versions[^1] : null);
	}

	/// <param name="Present">The assemblies of the package that the game contains, not only names in MonoScripts.</param>
	private sealed record PackageInput(
		string PackageName,
		string[] Assemblies,
		string[] Present,
		List<ScriptIdentity> Used,
		List<ScriptIdentity> Fingerprint,
		IReadOnlyCollection<string> Hints,
		EditorRecommendation? Editor);

	/// <summary>
	/// The highest version of a package that the other restored packages require.
	/// </summary>
	private static Minimum? GetRequirement(string packageName, IEnumerable<PackageDecision> decisions)
	{
		Minimum? result = null;
		foreach (PackageDecision other in decisions.OrderBy(d => d.PackageName, StringComparer.Ordinal))
		{
			if (other.Restored && other.PackageName != packageName && other.Dependencies.TryGetValue(packageName, out string? required)
				&& (result is null || PackageScriptIndex.ComparePackageVersions(required, result.Value.Version) > 0))
			{
				result = new Minimum(required, $"{other.PackageName} {other.Version} requires {packageName} {required} or newer");
			}
		}
		return result;
	}

	private static List<ScriptIdentity> Collect(string[] assemblies, IReadOnlyDictionary<string, IReadOnlyCollection<ScriptIdentity>> scripts)
	{
		return assemblies
			.SelectMany(a => scripts.TryGetValue(a, out IReadOnlyCollection<ScriptIdentity>? list) ? list : [])
			.Distinct()
			.OrderBy(s => s.Assembly, StringComparer.Ordinal).ThenBy(s => s.Namespace, StringComparer.Ordinal).ThenBy(s => s.Class, StringComparer.Ordinal)
			.ToList();
	}

	private static (PackageDecision, Dictionary<(string, string, string), UnityGuid>) Decide(PackageInput input, UnityVersion unityVersion, PackageScriptIndex index, Minimum? requirement, bool restoreUnusedPackages)
	{
		string packageName = input.PackageName;
		string[] assemblies = input.Assemblies;
		List<ScriptIdentity> used = input.Used;
		Dictionary<(string, string, string), UnityGuid> guids = [];

		List<Candidate> candidates = index.GetVersions(packageName)
			.Where(set => IsCompatible(set, unityVersion))
			.Select(set => Evaluate(set, assemblies, used, input.Fingerprint))
			.ToList();

		IReadOnlyList<PackageCandidate> candidateSummary = candidates
			.Select(c => new PackageCandidate(c.Set.Version, c.Set.Source, c.Mapped, c.Missing, c.Extra))
			.ToList();
		if (candidates.Count == 0)
		{
			return (new PackageDecision
			{
				PackageName = packageName,
				Assemblies = assemblies,
				Version = null,
				VersionEvidence = PackageVersionEvidence.None,
				Restored = false,
				Reason = "No version of the package is available locally or in the embedded index, so its script GUIDs are unknown.",
				ScriptCount = used.Count,
				UnresolvedScripts = used.Select(Format).ToList(),
			}, guids);
		}

		// Every assembly of the game that belongs to the package must be part of the chosen version;
		// otherwise it would disappear from the project, and code that uses it would not compile.
		// Assemblies that only MonoScripts name are not exported either way.
		List<Candidate> covering = candidates.Where(c => input.Present.All(c.Set.DefinesAssembly)).ToList();
		if (covering.Count == 0)
		{
			string[] missing = input.Present.Where(a => !candidates.Any(c => c.Set.DefinesAssembly(a))).ToArray();
			return (new PackageDecision
			{
				PackageName = packageName,
				Assemblies = assemblies,
				Version = null,
				VersionEvidence = PackageVersionEvidence.None,
				Restored = false,
				Reason = missing.Length > 0
					? $"No known version of the package defines {string.Join(", ", missing)}, so the assemblies are exported as before."
					: "No known version of the package defines all of these assemblies together, so they are exported as before.",
				ScriptCount = used.Count,
				UnresolvedScripts = used.Select(Format).ToList(),
				Candidates = candidateSummary,
			}, guids);
		}
		candidates = covering;

		// Versions the game cannot have used.
		string constraintNote = "";
		List<Minimum> minimums = [];
		if (input.Editor is { IsGameVersion: true, MinimumVersion: { } editorMinimum } editor)
		{
			minimums.Add(new Minimum(editorMinimum, $"Unity {editor.EditorVersion} accepts version {editorMinimum} or newer"));
		}
		if (requirement is not null)
		{
			minimums.Add(requirement.Value);
		}
		foreach (Minimum minimum in minimums)
		{
			List<Candidate> eligible = candidates.Where(c => PackageScriptIndex.ComparePackageVersions(c.Set.Version, minimum.Version) >= 0).ToList();
			if (eligible.Count > 0 && eligible.Max(c => c.Mapped) == candidates.Max(c => c.Mapped))
			{
				if (eligible.Count < candidates.Count)
				{
					constraintNote += $" {minimum.Reason}.";
				}
				candidates = eligible;
			}
			else
			{
				constraintNote += $" {minimum.Reason}, but no such version contains all of the game's scripts.";
			}
		}

		int best = candidates.Max(c => c.Mapped);
		List<Candidate> complete = candidates.Where(c => c.Mapped == best).ToList();
		// Extra script files only tell versions apart when the game has a MonoScript for most script files, as complete builds do.
		bool countExtra = input.Fingerprint.Count * 2 >= complete.Min(c => c.InGameAssemblies);
		VersionChoice choice = ChooseVersion(complete, input, unityVersion, countExtra);
		Candidate chosen = choice.Candidate;

		if (best < used.Count)
		{
			List<string> unresolved = used
				.Where(s => !chosen.Set.TryGetGuid(s.Assembly, s.Namespace, s.Class, out _, out _))
				.Select(Format)
				.ToList();
			return (new PackageDecision
			{
				PackageName = packageName,
				Assemblies = assemblies,
				Version = chosen.Set.Version,
				VersionEvidence = PackageVersionEvidence.Inferred,
				Source = chosen.Set.Source,
				Restored = false,
				Reason = $"{unresolved.Count} of {used.Count} scripts are not in any known version of the package (best: {chosen.Set.Version}). The assemblies are exported as before.{constraintNote}",
				ScriptCount = used.Count,
				MappedScriptCount = chosen.Mapped,
				MappedByTypeNameOnly = chosen.TypeNameOnly,
				UnresolvedScripts = unresolved,
				Candidates = candidateSummary,
			}, guids);
		}

		// Prefer the package's own files over the embedded copy of the same version.
		string note = "";
		if (!chosen.Set.IsLocal && index.GetLocalSet(packageName, chosen.Set.Version) is { } local)
		{
			Candidate localCandidate = Evaluate(local, assemblies, used, input.Fingerprint);
			if (localCandidate.Mapped == used.Count)
			{
				int differences = used.Count(s => chosen.Set.TryGetGuid(s.Assembly, s.Namespace, s.Class, out string? a, out _)
					&& local.TryGetGuid(s.Assembly, s.Namespace, s.Class, out string? b, out _)
					&& a != b);
				if (differences > 0)
				{
					note = $" {differences} GUIDs differ from the embedded index; the local package files are used.";
					Logger.Warning(LogCategory.Export, $"{differences} script GUIDs of {packageName}@{local.Version} differ between the embedded index and {local.Source}. The local files are used.");
				}
				chosen = localCandidate;
			}
		}

		foreach (ScriptIdentity script in used)
		{
			if (chosen.Set.TryGetGuid(script.Assembly, script.Namespace, script.Class, out string? guid, out _))
			{
				guids[(script.Assembly, script.Namespace, script.Class)] = UnityGuid.Parse(guid);
			}
		}

		// A package that the game has only the names of replaces nothing, so it is installed only for a restored package that needs it.
		if (used.Count == 0 && (!restoreUnusedPackages || input.Present.Length == 0))
		{
			return (new PackageDecision
			{
				PackageName = packageName,
				Assemblies = assemblies,
				Version = chosen.Set.Version,
				VersionEvidence = choice.Evidence,
				Source = chosen.Set.Source,
				Restored = false,
				InManifest = false,
				Reason = input.Present.Length == 0
					? "The game contains none of the package's assemblies, only MonoScripts that name them, and no component uses them, so nothing is exported for it. It is restored only if a restored package depends on it."
					: "No component uses a script of this package, so the game's own assemblies, which match its API exactly, are exported as before. It is restored only if a restored package depends on it.",
				ScriptCount = 0,
				Candidates = candidateSummary,
				Dependencies = chosen.Set.Dependencies ?? new Dictionary<string, string>(),
			}, guids);
		}

		string coverage = used.Count == 0
			? "The game has no MonoScripts from the package that are used; its assemblies are referenced."
			: $"All {used.Count} used scripts were found in version {chosen.Set.Version}.";
		Logger.Info(LogCategory.Export, $"Restoring package {packageName}@{chosen.Set.Version} for {string.Join(", ", assemblies)} ({chosen.Mapped} scripts, {choice.Evidence}: {choice.Reason})");
		return (new PackageDecision
		{
			PackageName = packageName,
			Assemblies = assemblies,
			Version = chosen.Set.Version,
			VersionEvidence = choice.Evidence,
			Source = chosen.Set.Source,
			Restored = true,
			Reason = $"{coverage} {choice.Reason}{constraintNote}{note}",
			ScriptCount = used.Count,
			MappedScriptCount = chosen.Mapped,
			MappedByTypeNameOnly = chosen.TypeNameOnly,
			Candidates = candidateSummary,
			Dependencies = chosen.Set.Dependencies ?? new Dictionary<string, string>(),
		}, guids);
	}

	private static Candidate Evaluate(PackageScriptSet set, string[] assemblies, List<ScriptIdentity> used, List<ScriptIdentity> fingerprint)
	{
		int mapped = 0;
		int typeNameOnly = 0;
		foreach (ScriptIdentity script in used)
		{
			if (set.TryGetGuid(script.Assembly, script.Namespace, script.Class, out _, out bool assemblyMatched))
			{
				mapped++;
				if (!assemblyMatched)
				{
					typeNameOnly++;
				}
			}
		}

		int missing = 0;
		HashSet<(string, string, string)> gameScripts = [];
		foreach (ScriptIdentity script in fingerprint)
		{
			gameScripts.Add((script.Assembly, script.Namespace, script.Class));
			if (!set.TryGetGuid(script.Assembly, script.Namespace, script.Class, out _, out bool assemblyMatched) || !assemblyMatched)
			{
				missing++;
			}
		}

		// Assemblies the game lacks, for example platform-specific ones, are not compared.
		HashSet<string> gameAssemblies = new(assemblies, StringComparer.Ordinal);
		int extra = 0;
		int inGameAssemblies = 0;
		foreach (string[] script in set.Scripts)
		{
			if (script.Length < 3 || !gameAssemblies.Contains(script[0]))
			{
				continue;
			}
			inGameAssemblies++;
			if (!gameScripts.Contains((script[0], script[1], script[2])) && !gameScripts.Contains((script[0], "", script[2])))
			{
				extra++;
			}
		}
		return new Candidate(set, mapped, typeNameOnly, missing, extra, inGameAssemblies);
	}

	/// <param name="options">Candidates that contain the most used scripts, ordered by version.</param>
	/// <param name="countExtra">Whether script files the game lacks count against a version.</param>
	private static VersionChoice ChooseVersion(List<Candidate> options, PackageInput input, UnityVersion unityVersion, bool countExtra)
	{
		int Distance(Candidate c) => c.Missing + (countExtra ? c.Extra : 0);
		string packageName = input.PackageName;
		bool bundled = KnownPackageCatalog.IsEditorBundled(packageName, unityVersion);

		// 1. The version the package's assembly declares.
		List<string> declared = input.Hints.Where(h => options.Any(o => o.Set.Version == h)).Distinct().ToList();
		if (declared.Count == 1)
		{
			List<Candidate> ofVersion = options.Where(o => o.Set.Version == declared[0]).ToList();
			return new(ofVersion.MinBy(Distance), PackageVersionEvidence.Exact, $"The game's package assembly declares version {declared[0]}.");
		}
		string hintNote = "";
		if (declared.Count == 0 && input.Hints.Count > 0)
		{
			List<string> known = input.Hints.Where(h => options.Any(o => o.Set.Version == h) || IsKnownVersion(h, options)).ToList();
			hintNote = known.Count > 0
				? $" The game's package assembly declares version {string.Join(", ", known)}, which lacks some of the game's scripts."
				: "";
		}

		// 2. The copy bundled with the game's exact editor version.
		if (bundled)
		{
			foreach (Candidate option in options)
			{
				if (option.Set.FindBundlingEditor(unityVersion, out bool exact) is { } editor && exact)
				{
					return new(option, PackageVersionEvidence.Exact, $"Unity {editor} bundles this version.{hintNote}");
				}
			}
		}

		// 3. The versions whose script files match the game's scripts best.
		int knownVersions = options.Select(o => o.Set.Version).Distinct().Count();
		int bestDistance = options.Min(Distance);
		List<Candidate> closest = options.Where(o => Distance(o) == bestDistance).ToList();
		List<string> closestVersions = closest.Select(o => o.Set.Version).Distinct().ToList();
		if (bestDistance == 0 && closestVersions.Count == 1 && knownVersions > 1)
		{
			string match = countExtra
				? "The game's scripts match the script files of this version exactly"
				: "This version contains all of the game's scripts";
			return new(closest[0], PackageVersionEvidence.Matched, $"{match}, and no other of the {knownVersions} known versions does.{hintNote}");
		}
		string fingerprintNote = closestVersions.Count < knownVersions
			? $" {closestVersions.Count} of {knownVersions} known versions match the game's scripts best ({(bestDistance == 0 ? "exactly" : $"{bestDistance} differences")})."
			: "";

		// 4. The copy bundled with the closest editor of the same major and minor version.
		if (bundled)
		{
			Candidate? closestBundle = null;
			string? closestEditor = null;
			foreach (Candidate option in closest)
			{
				string? editor = option.Set.FindBundlingEditor(unityVersion, out _);
				if (editor is not null && (closestEditor is null || IsCloser(editor, closestEditor, unityVersion)))
				{
					closestBundle = option;
					closestEditor = editor;
				}
			}
			if (closestBundle is not null)
			{
				return new(closestBundle.Value, PackageVersionEvidence.Inferred, $"Unity {closestEditor}, the closest available editor to the game's {unityVersion}, bundles this version.{fingerprintNote}{hintNote}");
			}
		}

		// 5. The version the game's editor release recommends, or the closest one.
		string? defaultVersion;
		string defaultSource;
		if (input.Editor is { Version: { } recommended } editorInfo)
		{
			defaultVersion = recommended;
			defaultSource = editorInfo.IsGameVersion
				? $"the version Unity {editorInfo.EditorVersion} recommends"
				: $"the version Unity {editorInfo.EditorVersion}, the closest available editor to the game's {unityVersion}, recommends";
		}
		else
		{
			defaultVersion = KnownPackageCatalog.GetDefaultVersion(packageName, unityVersion, input.Assemblies.Length > 0 ? input.Assemblies[0] : null);
			defaultSource = $"the default version for Unity {unityVersion.Major}.{unityVersion.Minor}";
		}
		if (defaultVersion is not null)
		{
			if (closest.Any(o => o.Set.Version == defaultVersion))
			{
				return new(Pick(closest, defaultVersion), PackageVersionEvidence.Inferred, $"{defaultVersion} is {defaultSource}.{fingerprintNote}{hintNote}");
			}
			List<Candidate> older = closest.Where(o => PackageScriptIndex.ComparePackageVersions(o.Set.Version, defaultVersion) < 0).ToList();
			if (older.Count > 0)
			{
				return new(Pick(closest, older[^1].Set.Version), PackageVersionEvidence.Inferred, $"It is the closest version older than {defaultVersion}, {defaultSource}.{fingerprintNote}{hintNote}");
			}
			// Every remaining option is newer than the default; they are ordered by version.
			return new(Pick(closest, closest[0].Set.Version), PackageVersionEvidence.Inferred, $"It is the closest version newer than {defaultVersion}, {defaultSource}.{fingerprintNote}{hintNote}");
		}

		// 6. Without a default, the newest compatible version.
		return new(Pick(closest, closest[^1].Set.Version), PackageVersionEvidence.Inferred, $"It is the newest compatible version that contains every used script.{fingerprintNote}{hintNote}");
	}

	/// <summary>
	/// True if a declared version is a plausible version of the package: between the oldest and the newest known version.
	/// </summary>
	private static bool IsKnownVersion(string version, List<Candidate> options)
	{
		return options.Count > 0
			&& PackageScriptIndex.ComparePackageVersions(version, options[0].Set.Version) >= 0
			&& PackageScriptIndex.ComparePackageVersions(version, options[^1].Set.Version) <= 0;
	}

	/// <summary>
	/// The first set of a version. Sets are ordered with local copies first.
	/// </summary>
	private static Candidate Pick(List<Candidate> options, string version)
	{
		return options.First(o => o.Set.Version == version);
	}

	private static bool IsCloser(string editor, string current, UnityVersion unityVersion)
	{
		int distance = Math.Abs(GetBuild(editor) - unityVersion.Build);
		int currentDistance = Math.Abs(GetBuild(current) - unityVersion.Build);
		return distance < currentDistance || (distance == currentDistance && string.CompareOrdinal(editor, current) < 0);
	}

	private static int GetBuild(string editorVersion)
	{
		string[] parts = editorVersion.Split('.');
		return parts.Length >= 3 && int.TryParse(new string(parts[2].TakeWhile(char.IsAsciiDigit).ToArray()), out int build) ? build : int.MaxValue / 2;
	}

	/// <summary>
	/// Packages declare the minimum Unity version they support in package.json.
	/// </summary>
	/// <remarks>
	/// The built-in packages of recent editors leave the minimum out. Such a copy is only compatible with games of the
	/// major and minor version of an editor that bundles it, or newer.
	/// </remarks>
	private static bool IsCompatible(PackageScriptSet set, UnityVersion unityVersion)
	{
		if (string.IsNullOrEmpty(set.Unity))
		{
			return set.Editors is not { Count: > 0 } || set.Editors.Any(editor => IsNotNewer(editor, unityVersion));
		}
		string[] parts = set.Unity.Split('.');
		if (parts.Length < 2 || !ushort.TryParse(parts[0], out ushort major) || !ushort.TryParse(parts[1], out ushort minor))
		{
			return true;
		}
		return unityVersion.GreaterThanOrEquals(major, minor);
	}

	/// <summary>
	/// True if an editor version, for example "6000.6.0f1", has the major and minor version of the game or an older one.
	/// </summary>
	private static bool IsNotNewer(string editorVersion, UnityVersion unityVersion)
	{
		string[] parts = editorVersion.Split('.');
		return parts.Length >= 2
			&& ushort.TryParse(parts[0], out ushort major)
			&& ushort.TryParse(parts[1], out ushort minor)
			&& unityVersion.GreaterThanOrEquals(major, minor);
	}

	private static string Format(ScriptIdentity script)
	{
		return string.IsNullOrEmpty(script.Namespace)
			? $"{script.Class} ({script.Assembly})"
			: $"{script.Namespace}.{script.Class} ({script.Assembly})";
	}
}
