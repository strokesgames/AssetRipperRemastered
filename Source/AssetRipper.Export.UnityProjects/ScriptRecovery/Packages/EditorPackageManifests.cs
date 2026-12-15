using System.Text.Json;
using System.Text.Json.Serialization;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Packages;

/// <summary>
/// What an editor release says about a package in its package manifest (Editor/Data/Resources/PackageManager/Editor/manifest.json).
/// </summary>
public sealed class EditorPackageInfo
{
	/// <summary>
	/// The version the editor recommends, which new projects get.
	/// </summary>
	[JsonPropertyName("version")]
	[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
	public string? Version { get; set; }

	/// <summary>
	/// The oldest version the editor accepts. The Package Manager upgrades older versions when a project is opened.
	/// </summary>
	[JsonPropertyName("minimumVersion")]
	[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
	public string? MinimumVersion { get; set; }
}

/// <param name="EditorVersion">The editor release the information comes from.</param>
/// <param name="IsGameVersion">True if that release is exactly the game's Unity version.</param>
public readonly record struct EditorRecommendation(string EditorVersion, bool IsGameVersion, string? Version, string? MinimumVersion);

/// <summary>
/// The package versions that editor releases recommend and accept.
/// </summary>
/// <remarks>
/// Read from the package manifests of installed editors, with an embedded copy for the editors the index was generated from.
/// </remarks>
public static class EditorPackageManifests
{
	private static readonly Lock CacheLock = new();
	private static Dictionary<string, Dictionary<string, EditorPackageInfo>>? local;

	/// <summary>
	/// Finds what the game's editor release, or the closest release of the same major and minor version, says about a package.
	/// </summary>
	public static EditorRecommendation? Find(string packageName, UnityVersion unityVersion, bool includeLocal)
	{
		Dictionary<string, Dictionary<string, EditorPackageInfo>> manifests = new(StringComparer.OrdinalIgnoreCase);
		foreach ((string editor, Dictionary<string, EditorPackageInfo> packages) in PackageScriptIndex.GetEmbedded().EditorManifests ?? [])
		{
			manifests[editor] = packages;
		}
		if (includeLocal)
		{
			foreach ((string editor, Dictionary<string, EditorPackageInfo> packages) in GetLocal())
			{
				manifests[editor] = packages;
			}
		}
		return Find(manifests, packageName, unityVersion);
	}

	internal static EditorRecommendation? Find(IReadOnlyDictionary<string, Dictionary<string, EditorPackageInfo>> manifests, string packageName, UnityVersion unityVersion)
	{
		string target = unityVersion.ToString();
		if (manifests.TryGetValue(target, out Dictionary<string, EditorPackageInfo>? exact) && exact.TryGetValue(packageName, out EditorPackageInfo? exactInfo))
		{
			return new EditorRecommendation(target, true, exactInfo.Version, exactInfo.MinimumVersion);
		}

		string? best = null;
		EditorPackageInfo? bestInfo = null;
		int bestDistance = int.MaxValue;
		foreach ((string editor, Dictionary<string, EditorPackageInfo> packages) in manifests.OrderBy(p => p.Key, StringComparer.Ordinal))
		{
			if (!packages.TryGetValue(packageName, out EditorPackageInfo? info) || !TryParse(editor, out int major, out int minor, out int build)
				|| major != unityVersion.Major || minor != unityVersion.Minor)
			{
				continue;
			}
			int distance = Math.Abs(build - unityVersion.Build);
			if (distance < bestDistance)
			{
				best = editor;
				bestInfo = info;
				bestDistance = distance;
			}
		}
		return best is null ? null : new EditorRecommendation(best, false, bestInfo!.Version, bestInfo.MinimumVersion);
	}

	/// <summary>
	/// Reads the package manifests of the installed editors, keeping the given packages.
	/// </summary>
	public static Dictionary<string, Dictionary<string, EditorPackageInfo>> ReadInstalled(IEnumerable<string>? packageNames)
	{
		HashSet<string>? filter = packageNames is null ? null : new(packageNames, StringComparer.Ordinal);
		Dictionary<string, Dictionary<string, EditorPackageInfo>> result = new(StringComparer.OrdinalIgnoreCase);
		foreach ((string version, string folder) in PackageLocations.GetEditors())
		{
			if (result.ContainsKey(version) || PackageLocations.GetEditorManifestPath(folder) is not { } path)
			{
				continue;
			}
			Dictionary<string, EditorPackageInfo>? packages = Read(path, filter);
			if (packages is not null)
			{
				result.Add(version, packages);
			}
		}
		return result;
	}

	private static Dictionary<string, Dictionary<string, EditorPackageInfo>> GetLocal()
	{
		lock (CacheLock)
		{
			// Every package is kept: a local manifest replaces the embedded one of the same editor, which also covers
			// packages outside the catalog, such as the dependencies of catalog packages.
			return local ??= ReadInstalled(null);
		}
	}

	private static Dictionary<string, EditorPackageInfo>? Read(string path, HashSet<string>? filter)
	{
		try
		{
			using JsonDocument document = JsonDocument.Parse(File.ReadAllText(path));
			if (document.RootElement.ValueKind != JsonValueKind.Object
				|| !document.RootElement.TryGetProperty("packages", out JsonElement packages) || packages.ValueKind != JsonValueKind.Object)
			{
				return null;
			}
			Dictionary<string, EditorPackageInfo> result = new(StringComparer.Ordinal);
			foreach (JsonProperty package in packages.EnumerateObject())
			{
				if ((filter is not null && !filter.Contains(package.Name)) || package.Value.ValueKind != JsonValueKind.Object)
				{
					continue;
				}
				EditorPackageInfo info = new()
				{
					Version = GetString(package.Value, "version"),
					MinimumVersion = GetString(package.Value, "minimumVersion"),
				};
				if (info.Version is not null || info.MinimumVersion is not null)
				{
					result.Add(package.Name, info);
				}
			}
			return result;
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			return null;
		}
	}

	private static string? GetString(JsonElement element, string property)
	{
		return element.TryGetProperty(property, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
	}

	private static bool TryParse(string editorVersion, out int major, out int minor, out int build)
	{
		string[] parts = editorVersion.Split('.');
		major = minor = build = 0;
		return parts.Length >= 3
			&& int.TryParse(parts[0], out major)
			&& int.TryParse(parts[1], out minor)
			&& int.TryParse(new string(parts[2].TakeWhile(char.IsAsciiDigit).ToArray()), out build);
	}
}
