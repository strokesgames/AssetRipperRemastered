using AsmResolver.DotNet;
using AssetRipper.Export.Configuration;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Packages;
using AssetRipper.Export.UnityProjects.Scripts;
using AssetRipper.Import.Logging;
using AssetRipper.Import.Structure.Assembly;
using AssetRipper.Import.Structure.Assembly.Managers;
using AssetRipper.Assets;
using AssetRipper.Processing;
using AssetRipper.SourceGenerated.Classes.ClassID_114;
using AssetRipper.SourceGenerated.Classes.ClassID_115;
using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery;

/// <summary>
/// Shared state of the script recovery features for one loaded game.
/// </summary>
/// <remarks>
/// Ownership is classified once, before any shell is generated, so that "Just Make It Compile"
/// never turns a package assembly into a fake clone, and "Restore Package Script References" sees the same classification.
/// </remarks>
public sealed class ScriptRecoveryContext
{
	private static readonly ConditionalWeakTable<GameData, ScriptRecoveryContext> Contexts = new();

	/// <summary>
	/// Whether package folders on this machine are searched. Tests turn this off for deterministic results.
	/// </summary>
	public static bool ScanLocalPackages { get; set; } = true;

	public static ScriptRecoveryContext Get(GameData gameData, FullConfiguration settings)
	{
		return Contexts.GetValue(gameData, data => new ScriptRecoveryContext(data, settings));
	}

	private ScriptRecoveryContext(GameData gameData, FullConfiguration settings)
	{
		Version = gameData.ProjectVersion;
		ReferenceAssemblies = UnityProjects.Scripts.ReferenceAssemblies.GetReferenceAssemblies(gameData.AssemblyManager, Version);

		Dictionary<string, AssemblyDefinition?> assemblies = new(StringComparer.Ordinal);
		if (gameData.AssemblyManager.IsSet)
		{
			foreach (AssemblyDefinition assembly in gameData.AssemblyManager.GetAssemblies())
			{
				if (assembly.Name is { } name)
				{
					assemblies.TryAdd(name.ToString(), assembly);
				}
			}
		}

		// Only scripts that components and assets actually use matter for references.
		// Builds also contain MonoScripts for structs and interfaces, which nothing can refer to.
		HashSet<IMonoScript> usedScripts = new(ReferenceEqualityComparer.Instance);
		List<IMonoScript> allScripts = [];
		foreach (IUnityObjectBase asset in gameData.GameBundle.FetchAssets())
		{
			if (asset is IMonoScript monoScript)
			{
				allScripts.Add(monoScript);
			}
			else if (asset is IMonoBehaviour behaviour && behaviour.ScriptP is IMonoScript used)
			{
				usedScripts.Add(used);
			}
		}

		Dictionary<string, HashSet<PackageRestorationPlanner.ScriptIdentity>> scripts = new(StringComparer.Ordinal);
		Dictionary<string, HashSet<PackageRestorationPlanner.ScriptIdentity>> everyScript = new(StringComparer.Ordinal);
		foreach (IMonoScript script in allScripts)
		{
			string assemblyName = script.GetAssemblyNameFixed();
			assemblies.TryAdd(assemblyName, null);
			PackageRestorationPlanner.ScriptIdentity identity = new(assemblyName, script.Namespace.String, script.ClassName_R.String);
			Add(everyScript, identity);
			if (usedScripts.Contains(script))
			{
				Add(scripts, identity);
			}
		}
		Scripts = scripts.ToDictionary(p => p.Key, p => (IReadOnlyCollection<PackageRestorationPlanner.ScriptIdentity>)p.Value, StringComparer.Ordinal);
		AllScripts = everyScript.ToDictionary(p => p.Key, p => (IReadOnlyCollection<PackageRestorationPlanner.ScriptIdentity>)p.Value, StringComparer.Ordinal);
		UsedScriptCount = usedScripts.Count;

		Dictionary<string, ScriptOwnership> ownership = new(StringComparer.Ordinal);
		foreach ((string name, AssemblyDefinition? assembly) in assemblies.OrderBy(p => p.Key, StringComparer.Ordinal))
		{
			ownership[name] = ScriptAssemblyClassifier.Classify(name, assembly, ReferenceAssemblies, Version);
		}
		Ownership = ownership;

		// The same check as the warning at load time, so a game loaded with script import off, or a Mono game, is not blamed on its metadata.
		ScriptingBackend detectedBackend = gameData.PlatformStructure?.Backend ?? ScriptingBackend.Unknown;
		if (Il2CppMetadataInspector.ShouldExplainMissingScripts(gameData.AssemblyManager.IsSet, settings.DisableScriptImport, detectedBackend))
		{
			ScriptLoadProblem = Il2CppMetadataInspector.Diagnose(gameData.PlatformStructure)?.Problem;
		}

		this.assemblies = assemblies;
		if (settings.ExportSettings.RestorePackageScriptReferences)
		{
			EnsurePackagePlan(settings);
		}
	}

	private readonly Dictionary<string, AssemblyDefinition?> assemblies;
	private PackageRestorationPlan? packagePlan;

	/// <summary>
	/// Creates the package plan if "Restore Package Script References" is enabled and it was not created yet.
	/// </summary>
	/// <returns>The plan, or an empty plan when the setting is disabled.</returns>
	public PackageRestorationPlan EnsurePackagePlan(FullConfiguration settings)
	{
		if (!settings.ExportSettings.RestorePackageScriptReferences)
		{
			return PackageRestorationPlan.Empty;
		}
		if (packagePlan is null)
		{
			try
			{
				packagePlan = CreatePackagePlan(settings);
			}
			catch (Exception ex) when (ex is not OutOfMemoryException)
			{
				// Package restoration must never break the export: everything is exported as before.
				Logger.Warning(LogCategory.Export, $"Package script references could not be restored: {ex}");
				PackagePlanError = ex.Message;
				packagePlan = PackageRestorationPlan.Empty;
			}
		}
		return packagePlan;
	}

	private PackageRestorationPlan CreatePackagePlan(FullConfiguration settings)
	{
		{
			Stopwatch stopwatch = Stopwatch.StartNew();
			Dictionary<string, string> packageAssemblies = new(StringComparer.Ordinal);
			foreach ((string name, ScriptOwnership owner) in Ownership)
			{
				if (owner == ScriptOwnership.UnityPackage
					&& (KnownPackageCatalog.GetPackageName(name, Version) ?? PackageScriptIndex.FindPackageDefining(name)) is { } package)
				{
					packageAssemblies[name] = package;
				}
			}
			Dictionary<string, IReadOnlyCollection<string>> versionHints = new(StringComparer.Ordinal);
			foreach (IGrouping<string, string> package in packageAssemblies.GroupBy(p => p.Value, p => p.Key, StringComparer.Ordinal))
			{
				SortedSet<string> declared = new(StringComparer.Ordinal);
				foreach (string assemblyName in package)
				{
					if (assemblies.TryGetValue(assemblyName, out AssemblyDefinition? assembly) && assembly is not null)
					{
						declared.UnionWith(PackageVersionProbe.FindDeclaredVersions(assembly));
					}
				}
				if (declared.Count > 0)
				{
					versionHints[package.Key] = declared;
				}
			}
			PackageScriptIndex index = PackageScriptIndex.Create(packageAssemblies.Values.Distinct(), ScanLocalPackages, Version);
			Dictionary<string, EditorRecommendation> editorRecommendations = new(StringComparer.Ordinal);
			foreach (string package in packageAssemblies.Values.Distinct())
			{
				if (EditorPackageManifests.Find(package, Version, ScanLocalPackages) is { } recommendation)
				{
					editorRecommendations[package] = recommendation;
				}
			}
			// Decompiling package code often does not compile, so in that mode the real packages are preferred.
			bool restoreUnused = settings.ExportSettings.ScriptExportMode == ScriptExportMode.Decompiled;
			// Builds keep the MonoScripts of assemblies that Unity leaves out of the player, such as UnityEngine.TestRunner.
			string[] absent = packageAssemblies.Keys.Where(name => assemblies.TryGetValue(name, out AssemblyDefinition? assembly) && assembly is null).ToArray();
			// Assemblies exported as before that no known package defines; a restored package's dependency may define one of them.
			string[] unattributed = Ownership
				.Where(p => p.Value is not (ScriptOwnership.GameSource or ScriptOwnership.UnityBuiltIn)
					&& !packageAssemblies.ContainsKey(p.Key)
					&& assemblies.TryGetValue(p.Key, out AssemblyDefinition? assembly) && assembly is not null)
				.Select(p => p.Key)
				.ToArray();
			PackageRestorationPlan plan = PackageRestorationPlanner.Create(packageAssemblies, Scripts, Version, index, versionHints, AllScripts, editorRecommendations, restoreUnused, absent, unattributed);
			PackageResolutionTime = stopwatch.Elapsed;
			Logger.Info(LogCategory.Export, $"Package script references: {plan.Decisions.Count(d => d.Restored)} of {plan.Decisions.Count} packages restored, {plan.RestoredScriptCount} scripts mapped in {stopwatch.ElapsedMilliseconds} ms");
			return plan;
		}
	}

	private static void Add(Dictionary<string, HashSet<PackageRestorationPlanner.ScriptIdentity>> scripts, PackageRestorationPlanner.ScriptIdentity identity)
	{
		if (!scripts.TryGetValue(identity.Assembly, out HashSet<PackageRestorationPlanner.ScriptIdentity>? set))
		{
			set = [];
			scripts.Add(identity.Assembly, set);
		}
		set.Add(identity);
	}

	public UnityVersion Version { get; }

	/// <summary>
	/// Engine and framework assemblies of the Unity version, with their GUIDs.
	/// </summary>
	public IReadOnlyDictionary<string, UnityGuid> ReferenceAssemblies { get; }

	/// <summary>
	/// The owner of every assembly that is loaded or referenced by a MonoScript.
	/// </summary>
	public IReadOnlyDictionary<string, ScriptOwnership> Ownership { get; }

	/// <summary>
	/// The number of MonoScripts that components or assets refer to.
	/// </summary>
	public int UsedScriptCount { get; }

	/// <summary>
	/// The game's MonoScripts that components or assets refer to, by assembly.
	/// </summary>
	public IReadOnlyDictionary<string, IReadOnlyCollection<PackageRestorationPlanner.ScriptIdentity>> Scripts { get; }

	/// <summary>
	/// All of the game's MonoScripts, used or not, by assembly.
	/// </summary>
	public IReadOnlyDictionary<string, IReadOnlyCollection<PackageRestorationPlanner.ScriptIdentity>> AllScripts { get; }

	/// <summary>
	/// Which packages are restored. Empty unless "Restore Package Script References" is enabled; see <see cref="EnsurePackagePlan"/>.
	/// </summary>
	public PackageRestorationPlan PackagePlan => packagePlan ?? PackageRestorationPlan.Empty;

	/// <summary>
	/// Why the package plan could not be created, if it failed.
	/// </summary>
	public string? PackagePlanError { get; private set; }

	public TimeSpan PackageResolutionTime { get; private set; }

	/// <summary>
	/// Why no scripts were loaded, when the game's IL2CPP metadata explains it; otherwise <see langword="null"/>.
	/// </summary>
	/// <remarks>
	/// See <see cref="Il2CppMetadataInspector"/>. Set only when <see cref="Il2CppMetadataInspector.ShouldExplainMissingScripts"/> allows it:
	/// the assembly manager has no scripting backend, script import is on, and the game is not a Mono or CoreCLR game.
	/// </remarks>
	public string? ScriptLoadProblem { get; }

	/// <summary>
	/// Errors the decompiler recorded while exporting scripts.
	/// </summary>
	public List<string> DecompilerErrors { get; } = [];

	/// <summary>
	/// Filled by the "Just Make It Compile" processor.
	/// </summary>
	public JustMakeItCompile.ShellGenerationReport? ShellReport { get; set; }

	/// <summary>
	/// Filled by the Level 3 method recovery.
	/// </summary>
	public Level3.Level3RecoveryReport? Level3Report { get; set; }

	public ScriptOwnership GetOwnership(string assemblyName)
	{
		return Ownership.TryGetValue(assemblyName, out ScriptOwnership owner)
			? owner
			: ScriptAssemblyClassifier.Classify(assemblyName, null, ReferenceAssemblies, Version);
	}
}
