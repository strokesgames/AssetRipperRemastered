using System.Formats.Tar;
using System.IO.Compression;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Packages;

/// <summary>
/// Reads the MonoScript identities of a Unity package from its folder or its .tgz archive.
/// </summary>
/// <remarks>
/// This is the authoritative source: GUIDs come from the package's own .meta files,
/// assembly names from its .asmdef files, and class names from the script file names, as Unity does it.
/// Editor-only and test assemblies are left out, because their scripts cannot be referenced by built games.
/// So are precompiled assemblies that no build can contain (see <see cref="PluginImporterSettings"/>).
/// </remarks>
public static partial class PackageFolderScanner
{
	/// <param name="packageFolder">A package folder, or a package archive (.tgz) as editors ship them.</param>
	public static PackageScriptSet? Scan(string packageFolder)
	{
		PackageFiles? files = IsArchive(packageFolder) ? PackageFiles.FromArchive(packageFolder) : PackageFiles.FromFolder(packageFolder);
		if (files is null)
		{
			return null;
		}
		PackageScriptSet? set = Scan(files);
		if (set is not null)
		{
			set.Source = packageFolder;
			if (PackageLocations.TryGetEditorVersion(packageFolder, out string? editorVersion))
			{
				set.Editors = [editorVersion];
			}
		}
		return set;
	}

	public static bool IsArchive(string path) => path.EndsWith(".tgz", StringComparison.OrdinalIgnoreCase);

	private static PackageScriptSet? Scan(PackageFiles files)
	{
		string? packageJson = files.ReadText("package.json");
		if (packageJson is null)
		{
			return null;
		}

		PackageScriptSet set = new();
		try
		{
			using JsonDocument document = JsonDocument.Parse(packageJson);
			JsonElement root = document.RootElement;
			if (root.ValueKind != JsonValueKind.Object)
			{
				return null;
			}
			set.Name = GetString(root, "name");
			set.Version = GetString(root, "version");
			set.Unity = GetString(root, "unity");
			if (root.TryGetProperty("dependencies", out JsonElement dependencies) && dependencies.ValueKind == JsonValueKind.Object)
			{
				foreach (JsonProperty dependency in dependencies.EnumerateObject())
				{
					// Engine modules are always available.
					if (dependency.Value.ValueKind == JsonValueKind.String && !dependency.Name.StartsWith("com.unity.modules.", StringComparison.Ordinal))
					{
						(set.Dependencies ??= new(StringComparer.Ordinal))[dependency.Name] = dependency.Value.GetString()!;
					}
				}
			}
		}
		catch (Exception ex) when (ex is JsonException or InvalidOperationException)
		{
			return null;
		}
		if (set.Name.Length == 0 || set.Version.Length == 0)
		{
			return null;
		}

		// The assembly definition of a folder applies to its subfolders that have none of their own.
		Dictionary<string, AssemblyDefinitionInfo?> asmdefByFolder = new(StringComparer.OrdinalIgnoreCase);
		foreach (string path in files.Paths.Where(p => p.EndsWith(".asmdef", StringComparison.OrdinalIgnoreCase)))
		{
			string folder = GetFolder(path);
			if (!asmdefByFolder.ContainsKey(folder))
			{
				asmdefByFolder.Add(folder, AssemblyDefinitionInfo.Read(files.ReadText(path), path));
			}
		}

		SortedSet<string> assemblies = new(StringComparer.Ordinal);
		List<string[]> scripts = [];
		foreach (string path in files.Paths.Where(p => p.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)))
		{
			string? guid = ReadGuid(files.ReadText(path + ".meta"));
			if (guid is null)
			{
				continue;
			}
			AssemblyDefinitionInfo? assembly = FindAssemblyDefinition(GetFolder(path), asmdefByFolder);
			if (assembly is null || !assembly.IsRuntime)
			{
				continue;
			}
			string className = path[(path.LastIndexOf('/') + 1)..^3];
			string @namespace = FindNamespace(files.ReadText(path) ?? "", className);
			assemblies.Add(assembly.Name);
			scripts.Add([assembly.Name, @namespace, className, guid]);
		}

		scripts.Sort(static (a, b) =>
		{
			for (int i = 0; i < 3; i++)
			{
				int comparison = string.CompareOrdinal(a[i], b[i]);
				if (comparison != 0)
				{
					return comparison;
				}
			}
			return 0;
		});
		set.Assemblies = assemblies.ToList();
		set.Scripts = scripts;
		List<string> precompiled = files.Paths
			.Where(p => p.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) && CanBeInPlayer(p, files, asmdefByFolder))
			.Select(p => p[(p.LastIndexOf('/') + 1)..^4])
			.Distinct(StringComparer.Ordinal)
			.Order(StringComparer.Ordinal)
			.ToList();
		set.PrecompiledAssemblies = precompiled.Count > 0 ? precompiled : null;
		return set;
	}

	/// <summary>
	/// Whether a player build can contain a precompiled assembly of the package.
	/// </summary>
	/// <remarks>
	/// Assemblies in the folder of an editor-only or test assembly definition are left out like the scripts there,
	/// and so are assemblies that their plugin importer settings keep out of players.
	/// </remarks>
	private static bool CanBeInPlayer(string path, PackageFiles files, Dictionary<string, AssemblyDefinitionInfo?> asmdefByFolder)
	{
		if (FindAssemblyDefinition(GetFolder(path), asmdefByFolder) is { IsRuntime: false })
		{
			return false;
		}
		return PluginImporterSettings.CanBeInPlayer(files.ReadText(path + ".meta"));
	}

	private static string GetFolder(string path)
	{
		int slash = path.LastIndexOf('/');
		return slash < 0 ? "" : path[..slash];
	}

	private static AssemblyDefinitionInfo? FindAssemblyDefinition(string folder, Dictionary<string, AssemblyDefinitionInfo?> asmdefByFolder)
	{
		while (true)
		{
			if (asmdefByFolder.TryGetValue(folder, out AssemblyDefinitionInfo? info))
			{
				return info;
			}
			if (folder.Length == 0)
			{
				return null;
			}
			folder = GetFolder(folder);
		}
	}

	internal static string? ReadGuid(string? meta)
	{
		if (meta is null)
		{
			return null;
		}
		Match match = GuidRegex().Match(meta);
		return match.Success ? match.Groups[1].Value : null;
	}

	/// <summary>
	/// Finds the namespace that contains the class named like the file. Unity uses that class for the MonoScript.
	/// </summary>
	public static string FindNamespace(string source, string className)
	{
		Regex classRegex = new($@"\b(?:class|struct)\s+{Regex.Escape(className)}\b");
		Stack<(string Name, int Depth)> namespaces = new();
		string? fileScoped = null;
		int depth = 0;
		foreach (string rawLine in source.Split('\n'))
		{
			string line = StripCommentsAndStrings(rawLine);
			Match namespaceMatch = NamespaceRegex().Match(line);
			if (namespaceMatch.Success)
			{
				if (namespaceMatch.Groups[2].Value == ";")
				{
					fileScoped = namespaceMatch.Groups[1].Value;
				}
				else
				{
					namespaces.Push((namespaceMatch.Groups[1].Value, depth));
				}
			}
			if (classRegex.IsMatch(line))
			{
				return CurrentNamespace(namespaces, fileScoped);
			}
			foreach (char c in line)
			{
				if (c == '{')
				{
					depth++;
				}
				else if (c == '}')
				{
					depth--;
					while (namespaces.Count > 0 && namespaces.Peek().Depth >= depth)
					{
						namespaces.Pop();
					}
				}
			}
		}
		// The class was not found, for example because it is generated. Use the first namespace in the file.
		Match first = NamespaceRegex().Match(source);
		return first.Success ? first.Groups[1].Value : "";
	}

	private static string CurrentNamespace(Stack<(string Name, int Depth)> namespaces, string? fileScoped)
	{
		IEnumerable<string> parts = namespaces.Reverse().Select(n => n.Name);
		if (fileScoped is not null)
		{
			parts = parts.Prepend(fileScoped);
		}
		return string.Join('.', parts);
	}

	private static string StripCommentsAndStrings(string line)
	{
		int comment = line.IndexOf("//", StringComparison.Ordinal);
		if (comment >= 0)
		{
			line = line[..comment];
		}
		return StringLiteralRegex().Replace(line, "\"\"");
	}

	private static string GetString(JsonElement element, string property)
	{
		return element.TryGetProperty(property, out JsonElement value) && value.ValueKind == JsonValueKind.String
			? value.GetString() ?? ""
			: "";
	}

	[GeneratedRegex(@"guid:\s*([0-9a-fA-F]{32})")]
	private static partial Regex GuidRegex();

	[GeneratedRegex(@"^\s*namespace\s+([\w.]+)\s*([;{]?)")]
	private static partial Regex NamespaceRegex();

	[GeneratedRegex(@"""(?:\\.|[^""\\])*""")]
	private static partial Regex StringLiteralRegex();

	/// <summary>
	/// The files of a package that matter for its scripts, by path relative to the package root with '/' separators, in ordinal order.
	/// </summary>
	private sealed class PackageFiles
	{
		private readonly Dictionary<string, string>? texts;
		private readonly string? root;

		private PackageFiles(IReadOnlyList<string> paths, Dictionary<string, string>? texts, string? root)
		{
			Paths = paths;
			this.texts = texts;
			this.root = root;
		}

		public IReadOnlyList<string> Paths { get; }

		public string? ReadText(string path)
		{
			if (texts is not null)
			{
				return texts.TryGetValue(path, out string? text) ? text : null;
			}
			string fullPath = Path.Combine(root!, path);
			try
			{
				return File.Exists(fullPath) ? File.ReadAllText(fullPath) : null;
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
			{
				return null;
			}
		}

		public static PackageFiles? FromFolder(string folder)
		{
			if (!File.Exists(Path.Combine(folder, "package.json")))
			{
				return null;
			}
			List<string> paths = [];
			Stack<string> pending = new();
			pending.Push("");
			while (pending.Count > 0)
			{
				string relative = pending.Pop();
				string current = relative.Length == 0 ? folder : Path.Combine(folder, relative);
				string[] files;
				string[] directories;
				try
				{
					files = Directory.GetFiles(current);
					directories = Directory.GetDirectories(current);
				}
				catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
				{
					continue;
				}
				foreach (string file in files)
				{
					string name = Path.GetFileName(file);
					if (IsRelevant(name))
					{
						paths.Add(relative.Length == 0 ? name : relative + "/" + name);
					}
				}
				foreach (string directory in directories)
				{
					string name = Path.GetFileName(directory);
					if (!IsIgnoredFolder(name))
					{
						pending.Push(relative.Length == 0 ? name : relative + "/" + name);
					}
				}
			}
			paths.Sort(StringComparer.Ordinal);
			return new PackageFiles(paths, null, folder);
		}

		public static PackageFiles? FromArchive(string archive)
		{
			Dictionary<string, string> texts = new(StringComparer.Ordinal);
			try
			{
				using FileStream stream = File.OpenRead(archive);
				using GZipStream decompressed = new(stream, CompressionMode.Decompress);
				using TarReader reader = new(decompressed);
				while (reader.GetNextEntry() is { } entry)
				{
					if (entry.EntryType is not (TarEntryType.RegularFile or TarEntryType.V7RegularFile) || entry.DataStream is null)
					{
						continue;
					}
					// Package archives keep everything in one top folder, usually "package".
					string name = entry.Name.Replace('\\', '/');
					int slash = name.IndexOf('/');
					if (slash < 0)
					{
						continue;
					}
					string path = name[(slash + 1)..];
					string[] parts = path.Split('/');
					if (!IsRelevant(parts[^1]) || parts[..^1].Any(IsIgnoredFolder))
					{
						continue;
					}
					if (path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
					{
						texts[path] = ""; // Only the name matters.
						continue;
					}
					using StreamReader text = new(entry.DataStream);
					texts[path] = text.ReadToEnd();
				}
			}
			catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or FormatException)
			{
				return null;
			}
			if (!texts.ContainsKey("package.json"))
			{
				return null;
			}
			return new PackageFiles(texts.Keys.Order(StringComparer.Ordinal).ToList(), texts, null);
		}

		private static bool IsRelevant(string fileName)
		{
			return fileName.Equals("package.json", StringComparison.Ordinal)
				|| fileName.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
				|| fileName.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)
				|| fileName.EndsWith(".cs.meta", StringComparison.OrdinalIgnoreCase)
				|| fileName.EndsWith(".dll.meta", StringComparison.OrdinalIgnoreCase)
				|| fileName.EndsWith(".asmdef", StringComparison.OrdinalIgnoreCase);
		}

		/// <summary>
		/// Unity ignores folders ending with '~' and hidden folders.
		/// </summary>
		private static bool IsIgnoredFolder(string name) => name.EndsWith('~') || name.StartsWith('.');
	}

	private sealed class AssemblyDefinitionInfo
	{
		public string Name { get; private init; } = "";

		/// <summary>
		/// False for editor-only and test assemblies.
		/// </summary>
		public bool IsRuntime { get; private init; }

		public static AssemblyDefinitionInfo? Read(string? text, string path)
		{
			if (text is null)
			{
				return null;
			}
			try
			{
				using JsonDocument document = JsonDocument.Parse(text, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
				JsonElement root = document.RootElement;
				if (root.ValueKind != JsonValueKind.Object)
				{
					return null;
				}
				string name = GetString(root, "name");
				if (name.Length == 0)
				{
					name = path[(path.LastIndexOf('/') + 1)..^".asmdef".Length];
				}
				bool editorOnly = ContainsString(root, "includePlatforms", "Editor") && CountStrings(root, "includePlatforms") == 1;
				bool test = ContainsString(root, "defineConstraints", "UNITY_INCLUDE_TESTS")
					|| ContainsString(root, "optionalUnityReferences", "TestAssemblies")
					|| ContainsString(root, "precompiledReferences", "nunit.framework.dll");
				return new AssemblyDefinitionInfo { Name = name, IsRuntime = !editorOnly && !test };
			}
			catch (Exception ex) when (ex is JsonException or InvalidOperationException)
			{
				return null;
			}
		}

		private static bool ContainsString(JsonElement root, string property, string value)
		{
			return root.TryGetProperty(property, out JsonElement array)
				&& array.ValueKind == JsonValueKind.Array
				&& array.EnumerateArray().Any(e => e.ValueKind == JsonValueKind.String && e.GetString() == value);
		}

		private static int CountStrings(JsonElement root, string property)
		{
			return root.TryGetProperty(property, out JsonElement array) && array.ValueKind == JsonValueKind.Array
				? array.GetArrayLength()
				: 0;
		}
	}
}
