using AssetRipper.Export.UnityProjects.ProjectRepair.Compilation;
using AssetRipper.Export.UnityProjects.Project;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Repairs;

/// <summary>
/// Lets an assembly of the project use an assembly that it does not see yet.
/// </summary>
/// <remarks>
/// Names of assemblies come from the game. A line for the compiler is only written if the name is nothing but a name, and only into a file
/// that has nothing but such lines.
/// </remarks>
internal static partial class ProjectReferences
{
	private const string ManifestPath = "Packages/manifest.json";
	private const string SettingsPath = "ProjectSettings/ProjectSettings.asset";
	private const string ModulePrefix = "UnityEngine.";
	private const string ModuleSuffix = "Module";
	private const string ModulePackagePrefix = "com.unity.modules.";
	private const string ModuleVersion = "1.0.0";

	private static readonly JsonSerializerOptions Indented = CreateIndented();

	/// <summary>
	/// Adds a reference in the way that the project needs for it.
	/// </summary>
	/// <param name="context">The project.</param>
	/// <param name="assembly">The name of the assembly that needs the reference.</param>
	/// <param name="library">The name of the assembly that it needs, with or without the extension.</param>
	/// <param name="isFramework">Whether the class library of the editor may be asked for it.</param>
	/// <returns>One sentence about the change, or null if there is none.</returns>
	public static string? Add(IRepairContext context, string assembly, string library, bool isFramework)
	{
		string name = library.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ? library[..^4] : library;
		ScriptProject project = context.Project;
		if (Find(project, assembly) is not { } own || string.Equals(name, assembly, StringComparison.Ordinal) || !PlainName.IsMatch(name))
		{
			return null;
		}
		if (Find(project, name) is { } other)
		{
			// Assemblies without a definition see all others, and no definition can name them.
			return own.DefinitionFile is not null && other.DefinitionFile is not null && !NeedsAssembly(project, name, assembly)
				? AddToDefinition(context.Files, own.DefinitionFile, name)
				: null;
		}
		if (project.Packages.Contains(name, StringComparer.Ordinal))
		{
			return own.DefinitionFile is null ? null : AddToDefinition(context.Files, own.DefinitionFile, name);
		}
		if (name.StartsWith(ModulePrefix, StringComparison.Ordinal))
		{
			return name.EndsWith(ModuleSuffix, StringComparison.Ordinal) ? AddModule(context, name) : null;
		}
		bool isInProject = project.Libraries.Any(path => string.Equals(Path.GetFileNameWithoutExtension(path), name, StringComparison.OrdinalIgnoreCase));
		return isFramework && !isInProject ? AddFrameworkLibrary(context.Files, own, name) : null;
	}

	/// <summary>
	/// Allows an assembly to have unsafe code.
	/// </summary>
	/// <returns>One sentence about the change, or null if there is none.</returns>
	public static string? AllowUnsafeCode(IRepairContext context, string assembly)
	{
		if (Find(context.Project, assembly) is not { AllowsUnsafeCode: false } own)
		{
			return null;
		}
		if (own.DefinitionFile is null)
		{
			string? settings = Read(context.Files, SettingsPath);
			if (settings is null || !UnsafeCodeSetting.IsMatch(settings))
			{
				return null;
			}
			context.Files.WriteText(SettingsPath, UnsafeCodeSetting.Replace(settings, "${1}1", 1));
			return "The settings of the project allow unsafe code.";
		}
		if (ReadObject(context.Files, own.DefinitionFile) is not { } definition)
		{
			return null;
		}
		definition["allowUnsafeCode"] = true;
		context.Files.WriteText(own.DefinitionFile, definition.ToJsonString(Indented));
		return $"{assembly} may have unsafe code.";
	}

	private static ScriptAssembly? Find(ScriptProject project, string name)
	{
		return project.Assemblies.FirstOrDefault(assembly => string.Equals(assembly.Name, name, StringComparison.Ordinal));
	}

	/// <summary>
	/// Whether an assembly needs another one, itself or through the ones that it needs. Unity does not compile a circle.
	/// </summary>
	private static bool NeedsAssembly(ScriptProject project, string assembly, string other)
	{
		HashSet<string> seen = new(StringComparer.Ordinal) { assembly };
		Queue<string> open = new([assembly]);
		while (open.TryDequeue(out string? name))
		{
			foreach (string reference in Find(project, name)?.References ?? [])
			{
				if (string.Equals(reference, other, StringComparison.Ordinal))
				{
					return true;
				}
				if (seen.Add(reference))
				{
					open.Enqueue(reference);
				}
			}
		}
		return false;
	}

	private static string? AddToDefinition(ProjectFiles files, string definitionFile, string name)
	{
		if (ReadObject(files, definitionFile) is not { } definition)
		{
			return null;
		}
		if (definition["references"] is not JsonArray references)
		{
			references = [];
			definition["references"] = references;
		}
		if (references.Any(reference => reference is JsonValue value && value.TryGetValue(out string? text) && string.Equals(text, name, StringComparison.Ordinal)))
		{
			return null;
		}
		references.Add((JsonNode?)JsonValue.Create(name));
		files.WriteText(definitionFile, definition.ToJsonString(Indented));
		return $"The assembly now refers to {name}.";
	}

	/// <remarks>
	/// Unity does not open a project whose manifest has a module that it does not know, so only those of the default manifest are added.
	/// </remarks>
	private static string? AddModule(IRepairContext context, string name)
	{
		string package = $"{ModulePackagePrefix}{name[ModulePrefix.Length..^ModuleSuffix.Length].ToLowerInvariant()}";
		if (context.Project.Modules.Contains(package) || !UnityVersion.TryParse(context.Project.UnityVersion, out UnityVersion version, out _))
		{
			return null;
		}
		if (!BuiltInPackageModules.Apply(PackageManifest.CreateDefault(version), version).Dependencies.ContainsKey(package)
			|| ReadObject(context.Files, ManifestPath) is not { } manifest
			|| manifest["dependencies"] is not JsonObject dependencies
			|| dependencies.ContainsKey(package))
		{
			return null;
		}
		dependencies[package] = ModuleVersion;
		context.Files.WriteText(ManifestPath, manifest.ToJsonString(Indented));
		return $"The project now has the module {package}.";
	}

	/// <remarks>
	/// Unity reads <c>csc.rsp</c> beside a definition for this assembly, and the one in <c>Assets</c> for the assemblies without a definition.
	/// </remarks>
	private static string? AddFrameworkLibrary(ProjectFiles files, ScriptAssembly own, string name)
	{
		string path = own.DefinitionFile is null ? "Assets/csc.rsp" : $"{own.DefinitionFile[..(own.DefinitionFile.LastIndexOf('/') + 1)]}csc.rsp";
		string[] lines = Read(files, path)?.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) ?? [];
		string line = $"-r:{name}.dll";
		if (own.FrameworkLibraries.Contains($"{name}.dll", StringComparer.OrdinalIgnoreCase) || lines.Contains(line, StringComparer.OrdinalIgnoreCase) || !lines.All(LibraryLine.IsMatch))
		{
			return null;
		}
		files.WriteText(path, string.Concat(lines.Append(line).Select(l => $"{l}\n")));
		return $"The assembly now uses {name}.dll of the class library.";
	}

	private static string? Read(ProjectFiles files, string path)
	{
		return files.Exists(path) ? files.ReadText(path) : null;
	}

	private static JsonObject? ReadObject(ProjectFiles files, string path)
	{
		try
		{
			return Read(files, path) is { } text ? JsonNode.Parse(text) as JsonObject : null;
		}
		catch (JsonException)
		{
			return null;
		}
	}

	private static JsonSerializerOptions CreateIndented()
	{
		JsonSerializerOptions options = new();
		options.WriteIndented = true;
		return options;
	}

	[GeneratedRegex(@"^[A-Za-z0-9_][A-Za-z0-9_.\-]*\z")]
	private static partial Regex PlainName { get; }

	[GeneratedRegex(@"^-r:[A-Za-z0-9_][A-Za-z0-9_.\-]*\.dll\z")]
	private static partial Regex LibraryLine { get; }

	[GeneratedRegex(@"(?<=^|\n)(  allowUnsafeCode: )0(?=\r?\n|\z)")]
	private static partial Regex UnsafeCodeSetting { get; }
}
