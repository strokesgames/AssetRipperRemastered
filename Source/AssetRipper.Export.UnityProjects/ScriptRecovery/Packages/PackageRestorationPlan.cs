using AssetRipper.Import.Structure.Assembly;
using AssetRipper.SourceGenerated.Classes.ClassID_115;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Packages;

/// <summary>
/// How a Unity package is handled for one export.
/// </summary>
public sealed record PackageDecision
{
	public required string PackageName { get; init; }

	/// <summary>
	/// The game assemblies that belong to the package.
	/// </summary>
	public required IReadOnlyList<string> Assemblies { get; init; }

	/// <summary>
	/// The chosen package version, or null if no usable version is known.
	/// </summary>
	public string? Version { get; init; }

	public PackageVersionEvidence VersionEvidence { get; init; }

	/// <summary>
	/// Where the GUIDs came from: a package folder, or "embedded".
	/// </summary>
	public string? Source { get; init; }

	/// <summary>
	/// True if the package's scripts are not exported and the package is added to the manifest.
	/// </summary>
	public bool Restored { get; init; }

	/// <summary>
	/// False if the package is left to the Package Manager to resolve, because another restored package requires a version
	/// that is not known to contain the game's scripts.
	/// </summary>
	public bool InManifest { get; init; } = true;

	/// <summary>
	/// The packages the chosen version depends on, with the versions it requires.
	/// </summary>
	public IReadOnlyDictionary<string, string> Dependencies { get; init; } = new Dictionary<string, string>();

	/// <summary>
	/// Why the package was or was not restored.
	/// </summary>
	public required string Reason { get; init; }

	/// <summary>
	/// The game's MonoScripts from these assemblies.
	/// </summary>
	public int ScriptCount { get; init; }

	/// <summary>
	/// MonoScripts that were found in the package.
	/// </summary>
	public int MappedScriptCount { get; init; }

	/// <summary>
	/// MonoScripts that were found only by namespace and class, because the assembly name differed.
	/// </summary>
	public int MappedByTypeNameOnly { get; init; }

	public IReadOnlyList<string> UnresolvedScripts { get; init; } = [];

	/// <summary>
	/// The versions that were considered.
	/// </summary>
	public IReadOnlyList<PackageCandidate> Candidates { get; init; } = [];
}

/// <summary>
/// A package version that was considered.
/// </summary>
/// <param name="Mapped">The game's used scripts that the version contains.</param>
/// <param name="Missing">The game's scripts, used or not, that the version lacks.</param>
/// <param name="Extra">Script files of the version that the game has no MonoScript for.</param>
public sealed record PackageCandidate(string Version, string Source, int Mapped, int Missing, int Extra);

public enum PackageVersionEvidence
{
	/// <summary>
	/// No version could be chosen.
	/// </summary>
	None,
	/// <summary>
	/// The game shows which version it used: the package's assembly declares its version,
	/// or the package ships with the editor and an editor of exactly the game's Unity version bundles it.
	/// </summary>
	Exact,
	/// <summary>
	/// The game's MonoScripts match the script files of this version exactly, and no other known version.
	/// </summary>
	Matched,
	/// <summary>
	/// The version was inferred from the scripts the game uses and the Unity version.
	/// It contains every script the game uses, but the game may have used another version.
	/// </summary>
	Inferred,
}

/// <summary>
/// The result of <see cref="PackageRestorationPlanner"/>: which package assemblies are restored, and where each of their MonoScripts points.
/// </summary>
public sealed class PackageRestorationPlan
{
	private readonly Dictionary<string, PackageDecision> decisionsByAssembly = new(StringComparer.Ordinal);
	private readonly Dictionary<(string Assembly, string Namespace, string Class), UnityGuid> guids = [];
	private readonly Dictionary<UnityGuid, (string Package, string Assembly, string Namespace, string Class)> scriptsByGuid = [];

	public PackageRestorationPlan(IEnumerable<PackageDecision> decisions, IEnumerable<KeyValuePair<(string, string, string), UnityGuid>> scriptGuids)
	{
		Decisions = decisions.OrderBy(d => d.PackageName, StringComparer.Ordinal).ToList();
		foreach (PackageDecision decision in Decisions)
		{
			foreach (string assembly in decision.Assemblies)
			{
				decisionsByAssembly[assembly] = decision;
			}
		}
		foreach ((var key, UnityGuid guid) in scriptGuids)
		{
			guids[key] = guid;
			string package = decisionsByAssembly.TryGetValue(key.Item1, out PackageDecision? decision) ? decision.PackageName : "";
			scriptsByGuid.TryAdd(guid, (package, key.Item1, key.Item2, key.Item3));
		}
	}

	/// <summary>
	/// Finds the restored package script with a GUID.
	/// </summary>
	public bool TryGetScriptByGuid(UnityGuid guid, out (string Package, string Assembly, string Namespace, string Class) script)
	{
		return scriptsByGuid.TryGetValue(guid, out script);
	}

	public static PackageRestorationPlan Empty { get; } = new([], []);

	public IReadOnlyList<PackageDecision> Decisions { get; }

	/// <summary>
	/// The dependencies to add to Packages/manifest.json.
	/// </summary>
	public IEnumerable<KeyValuePair<string, string>> Dependencies => Decisions
		.Where(d => d.Restored && d.InManifest && d.Version is not null)
		.Select(d => new KeyValuePair<string, string>(d.PackageName, d.Version!))
		.DistinctBy(p => p.Key);

	public bool IsRestored(string assemblyName)
	{
		return decisionsByAssembly.TryGetValue(assemblyName, out PackageDecision? decision) && decision.Restored;
	}

	public bool TryGetDecision(string assemblyName, [NotNullWhen(true)] out PackageDecision? decision)
	{
		return decisionsByAssembly.TryGetValue(assemblyName, out decision);
	}

	/// <summary>
	/// Gets the GUID of the package script for a restored MonoScript.
	/// </summary>
	public bool TryGetScriptGuid(IMonoScript script, out UnityGuid guid)
	{
		return guids.TryGetValue((script.GetAssemblyNameFixed(), script.Namespace.String, script.ClassName_R.String), out guid);
	}

	public int RestoredScriptCount => guids.Count;
}
