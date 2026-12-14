using AssetRipper.Assets;
using AssetRipper.Assets.Bundles;
using AssetRipper.Assets.Collections;
using AssetRipper.Export.Configuration;
using AssetRipper.GUI.Web.Paths;
using AssetRipper.Processing;
using System.Globalization;

namespace AssetRipper.GUI.Web.MCP;

/// <summary>
/// The IDs, indexes and statistics of one loaded game, built lazily and kept as long as the game is loaded.
/// </summary>
internal sealed class McpGameCache
{
	private readonly Lazy<IdTable> ids;
	private readonly Lazy<McpGameStats> stats;
	private readonly Lazy<ReferenceIndex> references;
	private readonly Lock resolverGate = new();
	private ScriptGuidResolver? resolver;

	/// <summary>
	/// Creates the cache of <paramref name="gameData"/>.
	/// </summary>
	public McpGameCache(GameData gameData, int generation)
	{
		GameData = gameData;
		Generation = generation;
		ids = new(() => IdTable.Create(gameData.GameBundle), LazyThreadSafetyMode.ExecutionAndPublication);
		stats = new(() => McpGameStats.Create(this), LazyThreadSafetyMode.ExecutionAndPublication);
		references = new(() => ReferenceIndex.Create(gameData.GameBundle), LazyThreadSafetyMode.ExecutionAndPublication);
	}

	/// <summary>
	/// The game.
	/// </summary>
	public GameData GameData { get; }

	/// <summary>
	/// The load generation, unique for every game loaded in this process.
	/// </summary>
	public int Generation { get; }

	/// <summary>
	/// The game's root bundle.
	/// </summary>
	public GameBundle Bundle => GameData.GameBundle;

	/// <summary>
	/// Counts, class statistics and the search index, computed on first use in one pass over all assets.
	/// </summary>
	public McpGameStats Stats => stats.Value;

	/// <summary>
	/// True once <see cref="Stats"/> has been computed.
	/// </summary>
	public bool HasStats => stats.IsValueCreated;

	/// <summary>
	/// The incoming references of every asset, built on first use.
	/// </summary>
	public ReferenceIndex References => references.Value;

	/// <summary>
	/// True once <see cref="References"/> has been built.
	/// </summary>
	public bool HasReferences => references.IsValueCreated;

	/// <summary>
	/// The ID of an asset: <c>a:&lt;bundle&gt;:&lt;collection&gt;:&lt;pathId&gt;</c>.
	/// </summary>
	public string AssetId(IUnityObjectBase asset)
	{
		return string.Create(CultureInfo.InvariantCulture, $"a:{CollectionKey(asset.Collection)}:{asset.PathID}");
	}

	/// <summary>
	/// The ID of a collection: <c>c:&lt;bundle&gt;:&lt;index&gt;</c>.
	/// </summary>
	public string CollectionId(AssetCollection collection) => $"c:{CollectionKey(collection)}";

	/// <summary>
	/// The ID of a bundle: <c>b:&lt;bundle&gt;</c>, where the root bundle is empty.
	/// </summary>
	public string BundleId(Bundle bundle)
	{
		return ids.Value.Bundles.TryGetValue(bundle, out string? key) ? $"b:{key}" : $"b:{Format(bundle.GetPath())}";
	}

	/// <summary>
	/// The ID of a scene: <c>s:&lt;bundle&gt;:&lt;index of its first collection&gt;</c>.
	/// </summary>
	public string SceneId(SceneDefinition scene)
	{
		return scene.Collections.Count > 0 ? $"s:{CollectionKey(scene.Collections[0])}" : $"s:?{scene.Name}";
	}

	/// <summary>
	/// The ID of a failed file in <paramref name="bundle"/>.
	/// </summary>
	public string FailedFileId(Bundle bundle, int index) => string.Create(CultureInfo.InvariantCulture, $"f:{BundleKey(bundle)}:{index}");

	/// <summary>
	/// The ID of a resource file in <paramref name="bundle"/>.
	/// </summary>
	public string ResourceId(Bundle bundle, int index) => string.Create(CultureInfo.InvariantCulture, $"r:{BundleKey(bundle)}:{index}");

	/// <summary>
	/// Resolves an asset from its ID, from the web interface's asset path JSON, or from <c>&lt;collection name&gt;#&lt;pathId&gt;</c>.
	/// </summary>
	/// <exception cref="McpToolException">The ID is malformed or no asset has it.</exception>
	public IUnityObjectBase ResolveAsset(string? id)
	{
		if (string.IsNullOrWhiteSpace(id))
		{
			throw McpToolException.Invalid("An asset id is required.", "Use an id from asset_search, such as 'a:0:2:-5784'.");
		}
		id = id.Trim();
		IUnityObjectBase? asset = null;
		if (id.StartsWith("a:", StringComparison.Ordinal))
		{
			int last = id.LastIndexOf(':');
			if (last > 2 && long.TryParse(id.AsSpan(last + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out long pathId))
			{
				asset = ResolveCollectionKey(id[2..last])?.TryGetAsset(pathId);
			}
			else
			{
				throw McpToolException.Invalid($"'{id}' is not a valid asset id.", "Asset ids look like 'a:0:2:-5784'.");
			}
		}
		else if (id.StartsWith('{'))
		{
			AssetPath path;
			try
			{
				path = AssetPath.FromJson(id);
			}
			catch (Exception ex) when (ex is System.Text.Json.JsonException or NotSupportedException)
			{
				throw McpToolException.Invalid($"'{id}' is not a valid asset path: {ex.Message}");
			}
			asset = Bundle.TryGetAsset(path);
		}
		else if (id.LastIndexOf('#') is int hash and > 0 && long.TryParse(id.AsSpan(hash + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out long namedPathId))
		{
			string name = id[..hash];
			asset = Bundle.FetchAssetCollections()
				.Where(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase))
				.Select(c => c.TryGetAsset(namedPathId))
				.FirstOrDefault(a => a is not null);
		}
		else
		{
			throw McpToolException.Invalid($"'{id}' is not a valid asset id.", "Use 'a:<bundle>:<collection>:<pathId>' from asset_search, or '<collection name>#<pathId>'.");
		}
		return asset ?? throw new McpToolException(McpErrorCode.NotFound, $"No asset has the id '{id}'.", "IDs change when another game is loaded; search again with asset_search.");
	}

	/// <summary>
	/// Resolves a collection from its ID (<c>c:</c> or <c>s:</c>) or its exact name, ignoring case.
	/// </summary>
	public AssetCollection? TryResolveCollection(string id)
	{
		if (id.StartsWith("c:", StringComparison.Ordinal) || id.StartsWith("s:", StringComparison.Ordinal))
		{
			return ResolveCollectionKey(id[2..]);
		}
		return Bundle.FetchAssetCollections().FirstOrDefault(c => string.Equals(c.Name, id, StringComparison.OrdinalIgnoreCase));
	}

	/// <summary>
	/// Resolves a bundle from its ID (<c>b:</c>).
	/// </summary>
	public Bundle? TryResolveBundle(string id)
	{
		string key = id.StartsWith("b:", StringComparison.Ordinal) ? id[2..] : id;
		return TryParseBundlePath(key, out BundlePath path) ? Bundle.TryGetBundle(path) : null;
	}

	/// <summary>
	/// Resolves a scene from its ID (<c>s:</c>) or its name or path, ignoring case.
	/// </summary>
	public SceneDefinition? TryResolveScene(string id)
	{
		if (id.StartsWith("s:", StringComparison.Ordinal) || id.StartsWith("c:", StringComparison.Ordinal))
		{
			return ResolveCollectionKey(id[2..])?.Scene;
		}
		List<SceneDefinition> scenes = Stats.Scenes;
		return scenes.FirstOrDefault(s => string.Equals(s.Name, id, StringComparison.OrdinalIgnoreCase))
			?? scenes.FirstOrDefault(s => string.Equals(s.Path, id, StringComparison.OrdinalIgnoreCase))
			?? scenes.FirstOrDefault(s => s.Path.EndsWith($"/{id}.unity", StringComparison.OrdinalIgnoreCase));
	}

	/// <summary>
	/// The script GUID resolver for the current settings, rebuilt when the script settings change.
	/// </summary>
	public ScriptGuidResolver GetScriptResolver(FullConfiguration settings)
	{
		string key = ScriptGuidResolver.GetSettingsKey(settings);
		lock (resolverGate)
		{
			if (resolver is null || resolver.SettingsKey != key)
			{
				resolver = new ScriptGuidResolver(GameData, settings);
			}
			return resolver;
		}
	}

	private string CollectionKey(AssetCollection collection)
	{
		return ids.Value.Collections.TryGetValue(collection, out string? key) ? key : FormatCollection(collection.GetPath());
	}

	private string BundleKey(Bundle bundle)
	{
		return ids.Value.Bundles.TryGetValue(bundle, out string? key) ? key : Format(bundle.GetPath());
	}

	private AssetCollection? ResolveCollectionKey(string key)
	{
		int separator = key.LastIndexOf(':');
		if (separator < 0
			|| !int.TryParse(key.AsSpan(separator + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out int index)
			|| !TryParseBundlePath(key[..separator], out BundlePath bundlePath))
		{
			throw McpToolException.Invalid($"'{key}' is not a valid collection key.", "Collection ids look like 'c:0:2'.");
		}
		return Bundle.TryGetCollection(new CollectionPath(bundlePath, index));
	}

	private static bool TryParseBundlePath(string text, out BundlePath path)
	{
		if (text.Length == 0)
		{
			path = default;
			return true;
		}
		string[] parts = text.Split('.');
		int[] indices = new int[parts.Length];
		for (int i = 0; i < parts.Length; i++)
		{
			if (!int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out indices[i]))
			{
				path = default;
				return false;
			}
		}
		path = new BundlePath(indices);
		return true;
	}

	private static string Format(BundlePath path)
	{
		return string.Join('.', path.Span.ToArray());
	}

	private static string FormatCollection(CollectionPath path)
	{
		return string.Create(CultureInfo.InvariantCulture, $"{Format(path.BundlePath)}:{path.Index}");
	}

	/// <summary>
	/// The keys of every bundle and collection, computed in one walk instead of one search per lookup.
	/// </summary>
	private sealed class IdTable
	{
		public Dictionary<Bundle, string> Bundles { get; } = new(ReferenceEqualityComparer.Instance);
		public Dictionary<AssetCollection, string> Collections { get; } = new(ReferenceEqualityComparer.Instance);

		public static IdTable Create(GameBundle root)
		{
			IdTable table = new();
			table.Add(root, "");
			return table;
		}

		private void Add(Bundle bundle, string key)
		{
			Bundles[bundle] = key;
			for (int i = 0; i < bundle.Collections.Count; i++)
			{
				Collections[bundle.Collections[i]] = string.Create(CultureInfo.InvariantCulture, $"{key}:{i}");
			}
			for (int i = 0; i < bundle.Bundles.Count; i++)
			{
				Add(bundle.Bundles[i], key.Length == 0 ? i.ToString(CultureInfo.InvariantCulture) : string.Create(CultureInfo.InvariantCulture, $"{key}.{i}"));
			}
		}
	}
}
