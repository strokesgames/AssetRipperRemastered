using System.Text.RegularExpressions;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Reports;

/// <summary>
/// Scans an exported project for MonoBehaviour script references and checks that each one resolves.
/// </summary>
/// <remarks>
/// A reference resolves when its GUID belongs to a script or assembly in the project's Assets folder,
/// to a restored package script, or to an engine assembly. Everything else shows up as "Missing (Mono Script)" in Unity.
/// The scan reads the exported files, so it validates what was actually written.
/// Files are read line by line, so large scenes and assets are not held in memory.
/// </remarks>
public static partial class MissingScriptScanner
{
	public enum ReferenceKind
	{
		GameScript,
		GameAssembly,
		PackageScript,
		BuiltIn,
		Missing,
	}

	public sealed record class ScriptReference(
		string AssetPath,
		string GameObjectPath,
		long FileId,
		string Guid,
		ReferenceKind Kind,
		string? Package,
		string? Script,
		string? Reason);

	public sealed class ScanResult
	{
		public List<ScriptReference> References { get; } = [];
		public int Count(ReferenceKind kind) => References.Count(r => r.Kind == kind);
		public int TmpReferences => References.Count(r => r.Kind == ReferenceKind.PackageScript && r.Script is not null && r.Script.StartsWith("TMPro.", StringComparison.Ordinal));
	}

	/// <param name="resolvePackageGuid">Finds a package script by GUID: package name and script name, or null.</param>
	/// <param name="builtInGuids">GUIDs of engine assemblies and engine resources.</param>
	/// <param name="describeGuid">Describes a GUID the exporter wrote for a MonoScript, for diagnostics. May return null.</param>
	public static ScanResult Scan(
		FileSystem fileSystem,
		string projectRoot,
		Func<string, (string Package, string Script)?> resolvePackageGuid,
		IReadOnlySet<string> builtInGuids,
		Func<string, string?> describeGuid)
	{
		ScanResult result = new();
		string assets = fileSystem.Path.Join(projectRoot, "Assets");
		if (!fileSystem.Directory.Exists(assets))
		{
			return result;
		}

		Dictionary<string, string> projectGuids = new(StringComparer.OrdinalIgnoreCase);
		foreach (string meta in fileSystem.Directory.EnumerateFiles(assets, "*.meta", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
		{
			if (ReadMetaGuid(fileSystem, meta) is { } guid)
			{
				projectGuids.TryAdd(guid, meta[..^".meta".Length]);
			}
		}

		foreach (string file in fileSystem.Directory.EnumerateFiles(assets, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
		{
			// Any Unity YAML file can hold MonoBehaviours: scenes, prefabs and assets, but also animator controllers
			// (state machine behaviours), timelines and others.
			if (file.EndsWith(".meta", StringComparison.OrdinalIgnoreCase) || !StartsWithYamlHeader(fileSystem, file))
			{
				continue;
			}
			using Stream stream = OpenAtStart(fileSystem, file);
			using StreamReader reader = new(stream);
			if (reader.ReadLine() is not { } header || !header.StartsWith("%YAML", StringComparison.Ordinal))
			{
				continue; // Binary assets
			}
			string relative = Path.GetRelativePath(projectRoot, file).Replace('\\', '/');
			ScanFile(reader, relative, projectGuids, resolvePackageGuid, builtInGuids, describeGuid, result);
		}
		return result;
	}

	/// <summary>
	/// Whether a file starts with "%YAML", reading only those bytes, so large binary files are skipped quickly.
	/// </summary>
	private static bool StartsWithYamlHeader(FileSystem fileSystem, string path)
	{
		using Stream stream = OpenAtStart(fileSystem, path);
		Span<byte> header = stackalloc byte[5];
		int read = 0;
		while (read < header.Length && stream.Read(header[read..]) is > 0 and int count)
		{
			read += count;
		}
		return read == header.Length && header.SequenceEqual("%YAML"u8);
	}

	/// <summary>
	/// Opens a file for reading from its start. Streams of in-memory file systems can share their position.
	/// </summary>
	private static Stream OpenAtStart(FileSystem fileSystem, string path)
	{
		Stream stream = fileSystem.File.OpenRead(path);
		if (stream.CanSeek)
		{
			stream.Position = 0;
		}
		return stream;
	}

	/// <summary>
	/// Reads the GUID from the first lines of a .meta file.
	/// </summary>
	private static string? ReadMetaGuid(FileSystem fileSystem, string meta)
	{
		using Stream stream = OpenAtStart(fileSystem, meta);
		using StreamReader reader = new(stream);
		for (int i = 0; i < 8 && reader.ReadLine() is { } line; i++)
		{
			Match match = GuidLineRegex().Match(line);
			if (match.Success)
			{
				return match.Groups[1].Value;
			}
		}
		return null;
	}

	private sealed class Document
	{
		public int ClassId;
		public long FileId;
		public string? Name;
		public long? GameObject;
		public long? Father;
		public long? ScriptFileId;
		public string ScriptGuid = "";
	}

	private static void ScanFile(
		TextReader reader,
		string assetPath,
		Dictionary<string, string> projectGuids,
		Func<string, (string Package, string Script)?> resolvePackageGuid,
		IReadOnlySet<string> builtInGuids,
		Func<string, string?> describeGuid,
		ScanResult result)
	{
		Dictionary<long, string> gameObjectNames = [];
		Dictionary<long, long> transformOwners = [];
		Dictionary<long, long> transformParents = [];
		Dictionary<long, long> gameObjectTransforms = [];
		List<Document> behaviours = [];

		Document? current = null;
		while (reader.ReadLine() is { } line)
		{
			Match header = DocumentHeaderRegex().Match(line);
			if (header.Success)
			{
				Finish(current);
				current = new Document { ClassId = int.Parse(header.Groups[1].Value), FileId = long.Parse(header.Groups[2].Value) };
				continue;
			}
			if (current is null || current.ClassId is not (1 or 4 or 224 or 114))
			{
				continue;
			}
			// Only the first occurrence of each property is the object's own; later ones belong to serialized data.
			if (current.ClassId == 1 && current.Name is null && NameRegex().Match(line) is { Success: true } name)
			{
				current.Name = name.Groups[1].Value.Trim();
			}
			else if (current.GameObject is null && GameObjectRegex().Match(line) is { Success: true } owner)
			{
				current.GameObject = long.Parse(owner.Groups[1].Value);
			}
			else if (current.ClassId is 4 or 224 && current.Father is null && FatherRegex().Match(line) is { Success: true } father)
			{
				current.Father = long.Parse(father.Groups[1].Value);
			}
			else if (current.ClassId == 114 && current.ScriptFileId is null && ScriptRegex().Match(line) is { Success: true } script)
			{
				current.ScriptFileId = long.Parse(script.Groups[1].Value);
				current.ScriptGuid = script.Groups[2].Success ? script.Groups[2].Value : "";
			}
		}
		Finish(current);

		void Finish(Document? document)
		{
			switch (document)
			{
				case { ClassId: 1 }:
					gameObjectNames[document.FileId] = document.Name ?? "";
					break;
				case { ClassId: 4 or 224 }:
					if (document.GameObject is { } gameObject)
					{
						transformOwners[document.FileId] = gameObject;
						gameObjectTransforms[gameObject] = document.FileId;
					}
					if (document.Father is { } parent)
					{
						transformParents[document.FileId] = parent;
					}
					break;
				case { ClassId: 114, ScriptFileId: not null }:
					behaviours.Add(document);
					break;
			}
		}

		foreach (Document behaviour in behaviours)
		{
			long scriptFileId = behaviour.ScriptFileId!.Value;
			string guid = behaviour.ScriptGuid;
			long ownerId = behaviour.GameObject ?? 0;
			string path = ownerId != 0 ? GetPath(ownerId, gameObjectNames, gameObjectTransforms, transformOwners, transformParents) : "";

			ReferenceKind kind;
			string? package = null;
			string? scriptName = null;
			string? reason = null;
			if (scriptFileId == 0 || guid.Length == 0)
			{
				kind = ReferenceKind.Missing;
				reason = "The script reference is empty.";
			}
			else if (projectGuids.TryGetValue(guid, out string? asset))
			{
				kind = asset.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ? ReferenceKind.GameAssembly : ReferenceKind.GameScript;
				scriptName = Path.GetFileNameWithoutExtension(asset);
			}
			else if (resolvePackageGuid(guid) is { } packageScript)
			{
				kind = ReferenceKind.PackageScript;
				package = packageScript.Package;
				scriptName = packageScript.Script;
			}
			else if (builtInGuids.Contains(guid))
			{
				kind = ReferenceKind.BuiltIn;
			}
			else
			{
				kind = ReferenceKind.Missing;
				scriptName = describeGuid(guid);
				reason = "No script, assembly or package in the project has this GUID.";
			}
			result.References.Add(new ScriptReference(assetPath, path, scriptFileId, guid, kind, package, scriptName, reason));
		}
	}

	private static string GetPath(long gameObject, Dictionary<long, string> names, Dictionary<long, long> gameObjectTransforms, Dictionary<long, long> transformOwners, Dictionary<long, long> transformParents)
	{
		List<string> parts = [];
		long current = gameObject;
		for (int depth = 0; depth < 256; depth++)
		{
			parts.Add(names.TryGetValue(current, out string? name) ? name : $"<{current}>");
			if (!gameObjectTransforms.TryGetValue(current, out long transform)
				|| !transformParents.TryGetValue(transform, out long parent)
				|| parent == 0
				|| !transformOwners.TryGetValue(parent, out long parentObject))
			{
				break;
			}
			current = parentObject;
		}
		parts.Reverse();
		return string.Join('/', parts);
	}

	[GeneratedRegex(@"guid:\s*([0-9a-fA-F]{32})")]
	private static partial Regex GuidLineRegex();

	[GeneratedRegex(@"^--- !u!(\d+) &(-?\d+)")]
	private static partial Regex DocumentHeaderRegex();

	[GeneratedRegex(@"^\s*m_Script:\s*\{fileID:\s*(-?\d+)(?:,\s*guid:\s*([0-9a-fA-F]{32}))?")]
	private static partial Regex ScriptRegex();

	[GeneratedRegex(@"^\s*m_GameObject:\s*\{fileID:\s*(-?\d+)")]
	private static partial Regex GameObjectRegex();

	[GeneratedRegex(@"^\s*m_Father:\s*\{fileID:\s*(-?\d+)")]
	private static partial Regex FatherRegex();

	[GeneratedRegex(@"^\s*m_Name:\s*(.*)$")]
	private static partial Regex NameRegex();
}
