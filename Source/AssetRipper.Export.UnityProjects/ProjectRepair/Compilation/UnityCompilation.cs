namespace AssetRipper.Export.UnityProjects.ProjectRepair.Compilation;

/// <summary>
/// What is left in a project after Unity has compiled its scripts.
/// </summary>
/// <param name="projectPath">The folder of the project.</param>
internal sealed class UnityCompilation(string projectPath)
{
	private readonly string library = Path.Join(projectPath, "Library");

	/// <summary>
	/// Whether a reference only is there because support for a platform is installed.
	/// </summary>
	public static bool IsForPlatform(string reference)
	{
		return reference.Replace('\\', '/').Contains("/PlaybackEngines/", StringComparison.Ordinal);
	}

	/// <summary>
	/// Finds the library of an assembly: a compiled one, or one that a package brought along.
	/// </summary>
	/// <param name="assembly">The name of the assembly.</param>
	public string? FindLibrary(string assembly)
	{
		string fileName = $"{assembly}.dll";
		string compiled = Path.Join(library, "ScriptAssemblies", fileName);
		if (File.Exists(compiled))
		{
			return compiled;
		}
		string cache = Path.Join(library, "PackageCache");
		return Directory.Exists(cache) ? Directory.EnumerateFiles(cache, fileName, SearchOption.AllDirectories).Order(StringComparer.Ordinal).FirstOrDefault() : null;
	}

	/// <summary>
	/// Finds the references that Unity gave an assembly for the editor.
	/// </summary>
	/// <param name="assembly">The name of the assembly.</param>
	/// <returns>The paths as Unity wrote them, or null if this version of Unity left no list behind.</returns>
	public IReadOnlyList<string>? FindReferences(string assembly)
	{
		// The folder of a build for the editor ends with E, the one of a player with P.
		string artifacts = Path.Join(library, "Bee", "artifacts");
		if (Directory.Exists(artifacts))
		{
			string? responseFile = Directory.EnumerateDirectories(artifacts, "*E.dag")
				.Select(folder => Path.Join(folder, $"{assembly}.rsp"))
				.Where(File.Exists)
				.MaxBy(File.GetLastWriteTimeUtc);
			if (responseFile is not null)
			{
				return [.. File.ReadLines(responseFile).Select(GetReference).OfType<string>()];
			}
		}

		// Unity 7 builds with MSBuild, and a build for the editor has the plain name of its configuration.
		string objects = Path.Join(library, "MSBuild", "obj");
		if (Directory.Exists(objects))
		{
			string? list = Directory.EnumerateDirectories(objects)
				.SelectMany(folder => Directory.EnumerateDirectories(folder))
				.Where(folder => !Path.GetFileName(folder).Contains('+') && File.Exists(Path.Join(folder, $"{assembly}.dll")))
				.Select(folder => Path.Join(folder, "Unity.ReferencePaths.txt"))
				.Where(File.Exists)
				.MaxBy(File.GetLastWriteTimeUtc);
			if (list is not null)
			{
				return [.. File.ReadLines(list).Where(line => line.Length > 0)];
			}
		}
		return null;
	}

	private static string? GetReference(string line)
	{
		foreach (string start in (ReadOnlySpan<string>)["-r:", "-reference:", "/r:", "/reference:"])
		{
			if (line.StartsWith(start, StringComparison.Ordinal))
			{
				return line[start.Length..].Trim('"');
			}
		}
		return null;
	}
}
