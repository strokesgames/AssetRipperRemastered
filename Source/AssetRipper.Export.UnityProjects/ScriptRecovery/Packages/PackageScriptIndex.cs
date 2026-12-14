using AssetRipper.Import.Logging;
using System.IO.Compression;
using System.Text.Json;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Packages;

/// <summary>
/// The MonoScript GUIDs of Unity packages, by package and version.
/// </summary>
/// <remarks>
/// Data is combined from two sources:
/// <list type="number">
/// <item>Package folders on this machine (Unity Package Manager cache and installed editors), read by <see cref="PackageFolderScanner"/>. This is preferred.</item>
/// <item>An embedded index, generated from real package folders, used when a package is not available locally.</item>
/// </list>
/// Scanned folders are cached in memory and on disk. A cache entry is invalidated when the package.json of its folder, or its archive, changes.
/// </remarks>
public sealed class PackageScriptIndex
{
	private const string EmbeddedResourceName = "AssetRipper.Export.UnityProjects.ScriptRecovery.Packages.PackageScriptIndex.json.gz";
	private static readonly Lock CacheLock = new();
	private static Dictionary<string, PackageScriptCacheEntry>? diskCache;
	private static PackageScriptIndexFile? embedded;

	private readonly Dictionary<string, List<PackageScriptSet>> setsByPackage = new(StringComparer.Ordinal);

	/// <summary>
	/// Local folders of versions that the embedded index also has. They are only read when that version is chosen.
	/// </summary>
	private readonly Dictionary<(string Name, string Version), string> deferredFolders = [];

	public PackageScriptIndex()
	{
	}

	/// <summary>
	/// Adds a set. A local set replaces a local set read from the same folder.
	/// </summary>
	/// <remarks>
	/// Sets of one version from different sources are all kept,
	/// because editors of different Unity versions can bundle different contents under one package version.
	/// Sets are ordered by version, then local before embedded, then by source, then by the order they were added.
	/// </remarks>
	public void Add(PackageScriptSet set)
	{
		if (!setsByPackage.TryGetValue(set.Name, out List<PackageScriptSet>? list))
		{
			list = [];
			setsByPackage.Add(set.Name, list);
		}
		if (set.IsLocal)
		{
			int existing = list.FindIndex(s => s.Source == set.Source);
			if (existing >= 0)
			{
				list[existing] = set;
				return;
			}
		}
		int index = list.FindIndex(s => Compare(s, set) > 0);
		list.Insert(index < 0 ? list.Count : index, set);
	}

	private static int Compare(PackageScriptSet a, PackageScriptSet b)
	{
		int comparison = ComparePackageVersions(a.Version, b.Version);
		if (comparison != 0)
		{
			return comparison;
		}
		comparison = b.IsLocal.CompareTo(a.IsLocal);
		return comparison != 0 ? comparison : string.CompareOrdinal(a.Source, b.Source);
	}

	public IReadOnlyList<PackageScriptSet> GetVersions(string packageName)
	{
		return setsByPackage.TryGetValue(packageName, out List<PackageScriptSet>? list) ? list : [];
	}

	public IEnumerable<string> PackageNames => setsByPackage.Keys.Order(StringComparer.Ordinal);

	/// <summary>
	/// Creates an index for the given packages from the embedded data and, optionally, the local package folders.
	/// </summary>
	/// <remarks>
	/// Local versions that the embedded index lacks are read immediately. Local versions it has are only read
	/// when they are chosen (see <see cref="GetLocalSet"/>), so the GUIDs still come from the local files without reading every version.
	/// The built-in packages of editors are only read from editors with the game's major and minor version.
	/// </remarks>
	public static PackageScriptIndex Create(IEnumerable<string> packageNames, bool scanLocalPackages, UnityVersion unityVersion)
	{
		PackageScriptIndex index = new();
		HashSet<string> names = new(packageNames, StringComparer.Ordinal);
		foreach (PackageScriptSet set in GetEmbedded().Packages)
		{
			if (names.Contains(set.Name))
			{
				set.Source = PackageScriptSet.EmbeddedSource;
				index.Add(set);
			}
		}
		if (scanLocalPackages)
		{
			foreach (string name in names.Order(StringComparer.Ordinal))
			{
				foreach (string folder in PackageLocations.FindPackageFolders(name))
				{
					if (PackageLocations.TryGetEditorVersion(folder, out string? editorVersion))
					{
						if (!IsSameMinorVersion(editorVersion, unityVersion))
						{
							continue; // Bundled with another editor, so not what this game used.
						}
					}
					else if (ReadVersion(folder, name) is { } version && index.HasEmbedded(name, version))
					{
						index.deferredFolders.TryAdd((name, version), folder);
						continue;
					}
					PackageScriptSet? set = ScanWithCache(folder);
					if (set is not null && set.Name == name)
					{
						index.Add(set);
					}
				}
			}
			SaveDiskCache();
		}
		return index;
	}

	private static bool IsSameMinorVersion(string editorVersion, UnityVersion unityVersion)
	{
		string[] parts = editorVersion.Split('.');
		return parts.Length >= 2
			&& ushort.TryParse(parts[0], out ushort major) && major == unityVersion.Major
			&& ushort.TryParse(parts[1], out ushort minor) && minor == unityVersion.Minor;
	}

	private bool HasEmbedded(string name, string version)
	{
		return setsByPackage.TryGetValue(name, out List<PackageScriptSet>? list) && list.Any(s => !s.IsLocal && s.Version == version);
	}

	/// <summary>
	/// Reads the local copy of a package version that the embedded index also has.
	/// </summary>
	/// <returns>The local set, or null if there is no local copy of that version.</returns>
	public PackageScriptSet? GetLocalSet(string name, string version)
	{
		if (!deferredFolders.TryGetValue((name, version), out string? folder))
		{
			return null;
		}
		PackageScriptSet? set = ScanWithCache(folder);
		SaveDiskCache();
		return set is not null && set.Name == name && set.Version == version ? set : null;
	}

	private static string? ReadVersion(string folder, string packageName)
	{
		if (PackageFolderScanner.IsArchive(folder))
		{
			return PackageLocations.TryGetArchiveVersion(folder, packageName, out string? archiveVersion) ? archiveVersion : null;
		}
		try
		{
			using JsonDocument document = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "package.json")));
			return document.RootElement.ValueKind == JsonValueKind.Object
				&& document.RootElement.TryGetProperty("version", out JsonElement version) && version.ValueKind == JsonValueKind.String
				? version.GetString()
				: null;
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			return null;
		}
	}

	internal static PackageScriptIndexFile GetEmbedded()
	{
		lock (CacheLock)
		{
			return embedded ??= LoadEmbedded();
		}
	}

	private static Dictionary<string, SortedSet<string>>? packagesByAssembly;

	/// <summary>
	/// Finds the package that defines an assembly, from the embedded index.
	/// </summary>
	/// <returns>The package name, or null when no package or more than one package defines the assembly.</returns>
	public static string? FindPackageDefining(string assemblyName)
	{
		Dictionary<string, SortedSet<string>> map;
		lock (CacheLock)
		{
			map = packagesByAssembly ??= CreatePackagesByAssembly(embedded ??= LoadEmbedded());
		}
		return map.TryGetValue(assemblyName, out SortedSet<string>? packages) && packages.Count == 1 ? packages.Min : null;
	}

	private static Dictionary<string, SortedSet<string>> CreatePackagesByAssembly(PackageScriptIndexFile file)
	{
		Dictionary<string, SortedSet<string>> map = new(StringComparer.Ordinal);
		foreach (PackageScriptSet set in file.Packages)
		{
			foreach (string assembly in set.Assemblies.Concat(set.PrecompiledAssemblies ?? []))
			{
				if (!map.TryGetValue(assembly, out SortedSet<string>? packages))
				{
					packages = new(StringComparer.Ordinal);
					map.Add(assembly, packages);
				}
				packages.Add(set.Name);
			}
		}
		return map;
	}

	private static PackageScriptIndexFile LoadEmbedded()
	{
		PackageScriptIndexFile result = new();
		try
		{
			using Stream? stream = typeof(PackageScriptIndex).Assembly.GetManifestResourceStream(EmbeddedResourceName);
			if (stream is not null)
			{
				using GZipStream decompressed = new(stream, CompressionMode.Decompress);
				result = JsonSerializer.Deserialize(decompressed, PackageScriptJsonContext.Default.PackageScriptIndexFile) ?? result;
			}
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			Logger.Warning(LogCategory.Export, $"The embedded package script index could not be read: {ex.Message}");
		}
		return result;
	}

	private static PackageScriptSet? ScanWithCache(string folder)
	{
		string fullPath = Path.GetFullPath(folder);
		long stamp = GetStamp(fullPath);
		lock (CacheLock)
		{
			Dictionary<string, PackageScriptCacheEntry> cache = LoadDiskCache();
			if (cache.TryGetValue(fullPath, out PackageScriptCacheEntry? entry) && entry.Stamp == stamp && entry.Set is not null)
			{
				entry.Set.Source = fullPath;
				return entry.Set;
			}
		}

		PackageScriptSet? set;
		try
		{
			set = PackageFolderScanner.Scan(fullPath);
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			// A broken package folder or archive must not stop the export.
			Logger.Warning(LogCategory.Export, $"Could not read the package {fullPath}: {ex.Message}");
			return null;
		}

		if (set is not null)
		{
			lock (CacheLock)
			{
				LoadDiskCache()[fullPath] = new PackageScriptCacheEntry { Folder = fullPath, Stamp = stamp, Set = set };
				diskCacheDirty = true;
			}
		}
		return set;
	}

	private static long GetStamp(string folder)
	{
		try
		{
			return File.GetLastWriteTimeUtc(PackageFolderScanner.IsArchive(folder) ? folder : Path.Combine(folder, "package.json")).Ticks;
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			return 0;
		}
	}

	private static bool diskCacheDirty;

	private static string GetDiskCachePath()
	{
		string root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
		return Path.Combine(root, "AssetRipper", "Cache", "PackageScriptIndexCache.json");
	}

	private static Dictionary<string, PackageScriptCacheEntry> LoadDiskCache()
	{
		if (diskCache is not null)
		{
			return diskCache;
		}
		diskCache = new(StringComparer.OrdinalIgnoreCase);
		try
		{
			string path = GetDiskCachePath();
			if (File.Exists(path))
			{
				using FileStream stream = File.OpenRead(path);
				PackageScriptCacheFile? file = JsonSerializer.Deserialize(stream, PackageScriptJsonContext.Default.PackageScriptCacheFile);
				if (file is not null && file.FormatVersion == PackageScriptIndexFile.CurrentFormatVersion)
				{
					foreach (PackageScriptCacheEntry entry in file.Entries)
					{
						diskCache[entry.Folder] = entry;
					}
				}
			}
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			// A damaged cache is rebuilt.
			diskCache.Clear();
			Logger.Verbose(LogCategory.Export, $"The package script index cache was not loaded: {ex.Message}");
		}
		return diskCache;
	}

	private static void SaveDiskCache()
	{
		lock (CacheLock)
		{
			if (!diskCacheDirty || diskCache is null)
			{
				return;
			}
			try
			{
				string path = GetDiskCachePath();
				Directory.CreateDirectory(Path.GetDirectoryName(path)!);
				PackageScriptCacheFile file = new() { Entries = diskCache.Values.OrderBy(e => e.Folder, StringComparer.Ordinal).ToList() };
				string temp = path + ".tmp";
				using (FileStream stream = File.Create(temp))
				{
					JsonSerializer.Serialize(stream, file, PackageScriptJsonContext.Default.PackageScriptCacheFile);
				}
				File.Move(temp, path, true);
				diskCacheDirty = false;
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
			{
				Logger.Verbose(LogCategory.Export, $"The package script index cache was not saved: {ex.Message}");
			}
		}
	}

	/// <summary>
	/// Compares package versions like "3.0.6", "1.0.0-preview.12" and "2.10.3".
	/// </summary>
	public static int ComparePackageVersions(string a, string b)
	{
		(int[] numbersA, string suffixA) = SplitVersion(a);
		(int[] numbersB, string suffixB) = SplitVersion(b);
		for (int i = 0; i < Math.Max(numbersA.Length, numbersB.Length); i++)
		{
			int partA = i < numbersA.Length ? numbersA[i] : 0;
			int partB = i < numbersB.Length ? numbersB[i] : 0;
			if (partA != partB)
			{
				return partA.CompareTo(partB);
			}
		}
		// A release is newer than its pre-releases.
		if (suffixA.Length == 0 && suffixB.Length == 0)
		{
			return 0;
		}
		if (suffixA.Length == 0)
		{
			return 1;
		}
		if (suffixB.Length == 0)
		{
			return -1;
		}
		return ComparePrerelease(suffixA, suffixB);
	}

	/// <summary>
	/// Compares pre-release identifiers as semantic versioning does: numbers numerically, so "preview.9" comes before "preview.12".
	/// </summary>
	private static int ComparePrerelease(string a, string b)
	{
		string[] partsA = a.Split('.');
		string[] partsB = b.Split('.');
		for (int i = 0; i < Math.Min(partsA.Length, partsB.Length); i++)
		{
			bool numericA = long.TryParse(partsA[i], out long numberA);
			bool numericB = long.TryParse(partsB[i], out long numberB);
			int comparison = (numericA, numericB) switch
			{
				(true, true) => numberA.CompareTo(numberB),
				(true, false) => -1,
				(false, true) => 1,
				_ => string.CompareOrdinal(partsA[i], partsB[i]),
			};
			if (comparison != 0)
			{
				return comparison;
			}
		}
		return partsA.Length.CompareTo(partsB.Length);
	}

	private static (int[] Numbers, string Suffix) SplitVersion(string version)
	{
		int dash = version.IndexOf('-');
		string core = dash >= 0 ? version[..dash] : version;
		string suffix = dash >= 0 ? version[(dash + 1)..] : "";
		int[] numbers = core.Split('.').Select(p => int.TryParse(p, out int n) ? n : 0).ToArray();
		return (numbers, suffix);
	}
}
