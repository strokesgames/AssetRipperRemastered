using AssetRipper.Assets;
using AssetRipper.Assets.Bundles;
using AssetRipper.Assets.Collections;
using AssetRipper.Import.AssetCreation;
using AssetRipper.Import.Structure.Assembly;
using AssetRipper.IO.Files;
using AssetRipper.IO.Files.ResourceFiles;
using AssetRipper.Primitives;
using AssetRipper.Processing.Prefabs;
using AssetRipper.SourceGenerated.Classes.ClassID_114;
using AssetRipper.SourceGenerated.Classes.ClassID_115;
using AssetRipper.SourceGenerated.Extensions;
using System.Diagnostics;

namespace AssetRipper.GUI.Web.MCP;

/// <summary>
/// Counts, class statistics, scripts, scenes and the search index of a game, computed in one pass over all assets.
/// </summary>
internal sealed class McpGameStats
{
	private McpGameStats()
	{
	}

	/// <summary>
	/// The number of bundles, including the root.
	/// </summary>
	public int BundleCount { get; private set; }

	/// <summary>
	/// The number of asset collections.
	/// </summary>
	public int CollectionCount { get; private set; }

	/// <summary>
	/// The number of assets.
	/// </summary>
	public int AssetCount { get; private set; }

	/// <summary>
	/// The number of MonoBehaviours.
	/// </summary>
	public int MonoBehaviourCount { get; private set; }

	/// <summary>
	/// The distinct Unity versions of the collections, highest first.
	/// </summary>
	public List<UnityVersion> UnityVersions { get; } = [];

	/// <summary>
	/// The build target of the first serialized collection.
	/// </summary>
	public string Platform { get; private set; } = "Unknown";

	/// <summary>
	/// Every scene, in load order.
	/// </summary>
	public List<SceneDefinition> Scenes { get; } = [];

	/// <summary>
	/// The hierarchy asset of each scene.
	/// </summary>
	public Dictionary<SceneDefinition, SceneHierarchyObject> SceneHierarchies { get; } = new(ReferenceEqualityComparer.Instance);

	/// <summary>
	/// The prefab hierarchy assets.
	/// </summary>
	public List<PrefabHierarchyObject> Prefabs { get; } = [];

	/// <summary>
	/// The number of assets per class name.
	/// </summary>
	public Dictionary<string, int> ClassCounts { get; } = new(StringComparer.Ordinal);

	/// <summary>
	/// The assets that could not be read, by class name.
	/// </summary>
	public Dictionary<string, int> UnreadableByClass { get; } = new(StringComparer.Ordinal);

	/// <summary>
	/// The number of assets that could not be read.
	/// </summary>
	public int UnreadableCount { get; private set; }

	/// <summary>
	/// The MonoBehaviours without a serialized structure, by script name.
	/// </summary>
	public Dictionary<string, int> StructurelessByScript { get; } = new(StringComparer.Ordinal);

	/// <summary>
	/// The number of MonoBehaviours without a serialized structure.
	/// </summary>
	public int StructurelessCount { get; private set; }

	/// <summary>
	/// Every MonoScript.
	/// </summary>
	public List<IMonoScript> MonoScripts { get; } = [];

	/// <summary>
	/// The MonoBehaviours that use each script.
	/// </summary>
	public Dictionary<IMonoScript, ScriptUsage> ScriptUsages { get; } = new(ReferenceEqualityComparer.Instance);

	/// <summary>
	/// The failed files with their bundle and index.
	/// </summary>
	public List<(Bundle Bundle, int Index, FailedFile File)> FailedFiles { get; } = [];

	/// <summary>
	/// The resource files with their bundle and index.
	/// </summary>
	public List<(Bundle Bundle, int Index, ResourceFile File)> Resources { get; } = [];

	/// <summary>
	/// One entry per asset, in load order, with the lowercase fields that searches compare.
	/// </summary>
	public List<SearchEntry> SearchIndex { get; } = [];

	/// <summary>
	/// How long the pass took.
	/// </summary>
	public long BuildMilliseconds { get; private set; }

	/// <summary>
	/// Computes the statistics of the game in <paramref name="cache"/>.
	/// </summary>
	public static McpGameStats Create(McpGameCache cache)
	{
		Stopwatch stopwatch = Stopwatch.StartNew();
		McpGameStats stats = new();
		stats.AddBundle(cache.Bundle);

		HashSet<UnityVersion> versions = [];
		foreach (AssetCollection collection in cache.Bundle.FetchAssetCollections())
		{
			stats.CollectionCount++;
			versions.Add(collection.Version);
			if (stats.Platform == "Unknown" && collection is SerializedAssetCollection)
			{
				stats.Platform = collection.Platform.ToString();
			}
			if (collection.Scene is { } scene && !stats.Scenes.Contains(scene))
			{
				stats.Scenes.Add(scene);
			}
			foreach (IUnityObjectBase asset in collection)
			{
				stats.Add(asset, collection.Scene);
			}
		}
		stats.UnityVersions.AddRange(versions.OrderByDescending(v => v));
		stats.BuildMilliseconds = stopwatch.ElapsedMilliseconds;
		return stats;
	}

	private void AddBundle(Bundle bundle)
	{
		BundleCount++;
		for (int i = 0; i < bundle.FailedFiles.Count; i++)
		{
			FailedFiles.Add((bundle, i, bundle.FailedFiles[i]));
		}
		for (int i = 0; i < bundle.Resources.Count; i++)
		{
			Resources.Add((bundle, i, bundle.Resources[i]));
		}
		foreach (Bundle child in bundle.Bundles)
		{
			AddBundle(child);
		}
	}

	private void Add(IUnityObjectBase asset, SceneDefinition? scene)
	{
		AssetCount++;
		string className = asset.ClassName;
		ClassCounts[className] = ClassCounts.GetValueOrDefault(className) + 1;
		string? scriptName = null;
		switch (asset)
		{
			case UnreadableObject:
				UnreadableCount++;
				UnreadableByClass[className] = UnreadableByClass.GetValueOrDefault(className) + 1;
				break;
			case IMonoScript monoScript:
				MonoScripts.Add(monoScript);
				scriptName = monoScript.GetFullName();
				break;
			case IMonoBehaviour monoBehaviour:
				{
					MonoBehaviourCount++;
					IMonoScript? script = monoBehaviour.ScriptP;
					scriptName = script?.GetFullName();
					bool structureless = monoBehaviour.Structure is null;
					if (structureless)
					{
						StructurelessCount++;
						string key = scriptName ?? "<no script>";
						StructurelessByScript[key] = StructurelessByScript.GetValueOrDefault(key) + 1;
					}
					if (script is not null)
					{
						ScriptUsage usage = ScriptUsages.GetValueOrDefault(script);
						ScriptUsages[script] = new ScriptUsage(usage.Instances + 1, usage.WithoutStructure + (structureless ? 1 : 0));
					}
				}
				break;
			case SceneHierarchyObject sceneHierarchy:
				SceneHierarchies[sceneHierarchy.Scene] = sceneHierarchy;
				break;
			case PrefabHierarchyObject prefab:
				Prefabs.Add(prefab);
				break;
		}
		SearchIndex.Add(new SearchEntry(asset, asset.GetBestName(), className, scriptName, scene));
	}

	/// <summary>
	/// How many MonoBehaviours use a script, and how many of them have no serialized structure.
	/// </summary>
	internal readonly record struct ScriptUsage(int Instances, int WithoutStructure);

	/// <summary>
	/// The searchable fields of one asset.
	/// </summary>
	internal readonly record struct SearchEntry(IUnityObjectBase Asset, string Name, string ClassName, string? ScriptName, SceneDefinition? Scene);
}
