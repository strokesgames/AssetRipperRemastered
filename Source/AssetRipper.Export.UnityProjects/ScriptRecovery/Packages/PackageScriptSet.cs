using System.Text.Json.Serialization;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Packages;

/// <summary>
/// The MonoScripts of one version of one Unity package.
/// </summary>
/// <remarks>
/// A MonoScript is identified the way Unity identifies it: by assembly, namespace and class name,
/// where the class name is the name of the script file. Its GUID comes from the script's .meta file,
/// and its file ID is always 11500000.
/// </remarks>
public sealed class PackageScriptSet
{
	[JsonPropertyName("name")]
	public string Name { get; set; } = "";

	[JsonPropertyName("version")]
	public string Version { get; set; } = "";

	/// <summary>
	/// The minimum Unity version from package.json, for example "2019.4". Empty if not specified.
	/// </summary>
	[JsonPropertyName("unity")]
	public string Unity { get; set; } = "";

	/// <summary>
	/// The runtime assemblies defined by the package.
	/// </summary>
	[JsonPropertyName("assemblies")]
	public List<string> Assemblies { get; set; } = [];

	/// <summary>
	/// Names of the precompiled assemblies (DLLs) the package contains.
	/// </summary>
	[JsonPropertyName("precompiled")]
	[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
	public List<string>? PrecompiledAssemblies { get; set; }

	/// <summary>
	/// True if the package defines an assembly with this name, from source or precompiled.
	/// </summary>
	public bool DefinesAssembly(string assemblyName)
	{
		return Assemblies.Contains(assemblyName, StringComparer.Ordinal)
			|| (PrecompiledAssemblies?.Contains(assemblyName, StringComparer.Ordinal) ?? false);
	}

	/// <summary>
	/// Assembly, namespace, class name and GUID of each runtime script.
	/// </summary>
	[JsonPropertyName("scripts")]
	public List<string[]> Scripts { get; set; } = [];

	/// <summary>
	/// Where the data came from: "embedded" or the package folder.
	/// </summary>
	[JsonIgnore]
	public string Source { get; set; } = "";

	/// <summary>
	/// The editors whose built-in packages contain exactly this content, for example "2022.3.62f3". Null if none.
	/// </summary>
	[JsonPropertyName("editors")]
	[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
	public List<string>? Editors { get; set; }

	/// <summary>
	/// The packages this version depends on, with the versions it requires, from package.json. Engine modules are left out.
	/// </summary>
	[JsonPropertyName("dependencies")]
	[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
	public Dictionary<string, string>? Dependencies { get; set; }

	[JsonIgnore]
	public bool IsLocal => Source != EmbeddedSource;

	/// <summary>
	/// Finds the editor that bundles this content and is closest to a Unity version with the same major and minor version.
	/// </summary>
	/// <param name="exact">True if the editor has exactly the given version.</param>
	/// <returns>The editor version, or null if no editor of the same major and minor version bundles this content.</returns>
	public string? FindBundlingEditor(UnityVersion unityVersion, out bool exact)
	{
		exact = false;
		string? best = null;
		int bestDistance = int.MaxValue;
		string target = unityVersion.ToString();
		foreach (string editor in Editors ?? [])
		{
			if (string.Equals(editor, target, StringComparison.OrdinalIgnoreCase))
			{
				exact = true;
				return editor;
			}
			string[] parts = editor.Split('.');
			if (parts.Length < 3
				|| !int.TryParse(parts[0], out int major) || major != unityVersion.Major
				|| !int.TryParse(parts[1], out int minor) || minor != unityVersion.Minor
				|| !int.TryParse(new string(parts[2].TakeWhile(char.IsAsciiDigit).ToArray()), out int build))
			{
				continue;
			}
			int distance = Math.Abs(build - unityVersion.Build);
			if (distance < bestDistance || (distance == bestDistance && string.CompareOrdinal(editor, best) < 0))
			{
				best = editor;
				bestDistance = distance;
			}
		}
		return best;
	}

	public const string EmbeddedSource = "embedded";

	private Dictionary<(string Assembly, string Namespace, string Class), string>? byFullName;
	private Dictionary<(string Namespace, string Class), string>? byTypeName;
	private Dictionary<(string Assembly, string Class), string?>? byAssemblyAndClass;

	/// <summary>
	/// Finds the GUID of a script.
	/// </summary>
	/// <param name="assemblyMatched">True if the assembly name also matched.</param>
	public bool TryGetGuid(string assembly, string @namespace, string className, [NotNullWhen(true)] out string? guid, out bool assemblyMatched)
	{
		EnsureLookups();
		if (byFullName.TryGetValue((assembly, @namespace, className), out guid))
		{
			assemblyMatched = true;
			return true;
		}
		if (@namespace.Length == 0 && byAssemblyAndClass.TryGetValue((assembly, className), out guid) && guid is not null)
		{
			// Unity leaves the namespace of a MonoScript empty when the file has no class named like it (structs, interfaces, enums).
			assemblyMatched = true;
			return true;
		}
		assemblyMatched = false;
		return byTypeName.TryGetValue((@namespace, className), out guid);
	}

	[MemberNotNull(nameof(byFullName), nameof(byTypeName), nameof(byAssemblyAndClass))]
	private void EnsureLookups()
	{
		if (byFullName is not null && byTypeName is not null && byAssemblyAndClass is not null)
		{
			return;
		}
		Dictionary<(string, string, string), string> full = [];
		Dictionary<(string, string), string> partial = [];
		Dictionary<(string, string), string?> assemblyAndClass = [];
		foreach (string[] script in Scripts)
		{
			if (script.Length < 4)
			{
				continue;
			}
			full.TryAdd((script[0], script[1], script[2]), script[3]);
			partial.TryAdd((script[1], script[2]), script[3]);
			if (!assemblyAndClass.TryAdd((script[0], script[2]), script[3]))
			{
				// Ambiguous: the same file name in two namespaces of one assembly.
				assemblyAndClass[(script[0], script[2])] = null;
			}
		}
		byFullName = full;
		byTypeName = partial;
		byAssemblyAndClass = assemblyAndClass;
	}
}

public sealed class PackageScriptIndexFile
{
	[JsonPropertyName("formatVersion")]
	public int FormatVersion { get; set; } = CurrentFormatVersion;

	[JsonPropertyName("packages")]
	public List<PackageScriptSet> Packages { get; set; } = [];

	/// <summary>
	/// The package manifests of the editors the index was generated from: editor version, then package name.
	/// </summary>
	[JsonPropertyName("editorManifests")]
	[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
	public Dictionary<string, Dictionary<string, EditorPackageInfo>>? EditorManifests { get; set; }

	public const int CurrentFormatVersion = 3;
}

public sealed class PackageScriptCacheEntry
{
	[JsonPropertyName("folder")]
	public string Folder { get; set; } = "";

	/// <summary>
	/// Last write time of package.json, in ticks. A different value invalidates the entry.
	/// </summary>
	[JsonPropertyName("stamp")]
	public long Stamp { get; set; }

	[JsonPropertyName("set")]
	public PackageScriptSet? Set { get; set; }
}

/// <summary>
/// The scanned package folders that are kept on disk between runs.
/// </summary>
public sealed class PackageScriptCacheFile
{
	[JsonPropertyName("formatVersion")]
	public int FormatVersion { get; set; } = CurrentFormatVersion;

	[JsonPropertyName("entries")]
	public List<PackageScriptCacheEntry> Entries { get; set; } = [];

	/// <summary>
	/// Whether the entries were written by the current scanner. Older entries are not used, so their folders are scanned again.
	/// </summary>
	[JsonIgnore]
	public bool IsCurrent => FormatVersion == CurrentFormatVersion;

	/// <summary>
	/// The version of the cache, which changes whenever <see cref="PackageFolderScanner"/> records something differently.
	/// </summary>
	/// <remarks>
	/// Entries are only invalidated when their package files change, so a cache written by an older scanner would keep its results.
	/// Version 4: precompiled assemblies are recorded only when their names identify the package (see <see cref="PluginImporterSettings"/>).
	/// </remarks>
	public const int CurrentFormatVersion = 4;
}

[JsonSourceGenerationOptions(WriteIndented = false)]
[JsonSerializable(typeof(PackageScriptIndexFile))]
[JsonSerializable(typeof(PackageScriptCacheFile))]
internal sealed partial class PackageScriptJsonContext : JsonSerializerContext;
