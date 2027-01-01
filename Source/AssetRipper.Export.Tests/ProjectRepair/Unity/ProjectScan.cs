using AssetRipper.Export.UnityProjects.ProjectRepair.Compilation;
using System.Reflection.PortableExecutable;
using System.Text.Json;

namespace AssetRipper.Export.Tests.ProjectRepair.Unity;

/// <summary>
/// Finds the scripts, definitions and libraries of any Unity project, as far as <see cref="UnityProofValidation"/> needs them.
/// </summary>
internal static class ProjectScan
{
	public static ScriptProject Read(string projectPath)
	{
		string assets = Path.Combine(projectPath, "Assets");
		Dictionary<string, (string Name, string File)> definitions = new(StringComparer.OrdinalIgnoreCase);
		foreach (string file in Directory.EnumerateFiles(assets, "*.asmdef", SearchOption.AllDirectories))
		{
			using JsonDocument document = JsonDocument.Parse(File.ReadAllText(file));
			definitions.Add(Path.GetDirectoryName(file)!, (document.RootElement.GetProperty("name").GetString()!, GetRelativePath(projectPath, file)));
		}

		Dictionary<string, (string? File, List<string> Sources)> assemblies = new(StringComparer.Ordinal);
		foreach (string source in Directory.EnumerateFiles(assets, "*.cs", SearchOption.AllDirectories))
		{
			(string name, string? file) = FindOwner(source, assets, definitions);
			if (!assemblies.TryGetValue(name, out (string? File, List<string> Sources) assembly))
			{
				assembly = (file, []);
				assemblies.Add(name, assembly);
			}
			assembly.Sources.Add(GetRelativePath(projectPath, source));
		}
		return new ScriptProject(
			File.ReadAllText(Path.Combine(projectPath, "ProjectSettings", "ProjectVersion.txt")).Split('\n')[0].Split(' ')[^1].Trim(),
			[.. assemblies.Select(pair => new ScriptAssembly(pair.Key, pair.Value.File, pair.Value.Sources, [], ReadOptions(projectPath, pair.Value.File), false))],
			[.. Directory.EnumerateFiles(assets, "*.dll", SearchOption.AllDirectories).Where(IsManaged).Select(file => GetRelativePath(projectPath, file))],
			new HashSet<string>(),
			false,
			[]);
	}

	private static (string Name, string? File) FindOwner(string source, string assets, Dictionary<string, (string Name, string File)> definitions)
	{
		for (string folder = Path.GetDirectoryName(source)!; folder.Length >= assets.Length; folder = Path.GetDirectoryName(folder)!)
		{
			if (definitions.TryGetValue(folder, out (string Name, string File) definition))
			{
				return definition;
			}
		}
		string[] folders = Path.GetRelativePath(assets, source).Split(Path.DirectorySeparatorChar);
		string name = folders[0] is "Plugins" or "Standard Assets" ? "Assembly-CSharp-firstpass" : "Assembly-CSharp";
		return (folders.SkipLast(1).Contains("Editor") ? name.Replace("Assembly-CSharp", "Assembly-CSharp-Editor", StringComparison.Ordinal) : name, null);
	}

	/// <summary>
	/// The additional libraries of an assembly. These projects are made for tests, so their options can be trusted.
	/// </summary>
	private static List<string> ReadOptions(string projectPath, string? definition)
	{
		string file = Path.Combine(projectPath, definition is null ? "Assets" : Path.GetDirectoryName(definition)!, "csc.rsp");
		return File.Exists(file) ? [.. File.ReadAllLines(file).Where(line => line.StartsWith("-r:", StringComparison.Ordinal)).Select(line => line[3..])] : [];
	}

	private static bool IsManaged(string file)
	{
		using PEReader reader = new(File.OpenRead(file));
		return reader.HasMetadata;
	}

	private static string GetRelativePath(string projectPath, string file)
	{
		return Path.GetRelativePath(projectPath, file).Replace(Path.DirectorySeparatorChar, '/');
	}
}
