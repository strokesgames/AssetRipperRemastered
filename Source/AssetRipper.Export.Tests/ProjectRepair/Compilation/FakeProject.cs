using AssetRipper.Export.UnityProjects.ProjectRepair;

namespace AssetRipper.Export.Tests.ProjectRepair.Compilation;

/// <summary>
/// An exported project on the disk with only what a test puts into it.
/// </summary>
internal sealed class FakeProject : IDisposable
{
	private readonly string root = Path.Combine(Path.GetTempPath(), "AssetRipperTests", $"FakeProject_{Guid.NewGuid():N}");

	public FakeProject()
	{
		Files = new ProjectFiles(Path.Combine(root, "ExportedProject"), Path.Combine(root, "AuxiliaryFiles", "ProjectRepair", "Work"));
		GameAssemblies = Path.Combine(root, "AuxiliaryFiles", "ProjectRepair", "Game");
		Directory.CreateDirectory(Files.ProjectPath);
		Directory.CreateDirectory(GameAssemblies);
	}

	public ProjectFiles Files { get; }
	public string GameAssemblies { get; }

	/// <summary>
	/// Adds a file to the project, as the export would.
	/// </summary>
	public void Add(string path, string text = "")
	{
		string file = Path.Combine(Files.ProjectPath, path);
		Directory.CreateDirectory(Path.GetDirectoryName(file)!);
		File.WriteAllText(file, text);
	}

	public void AddDefinition(string path, string name, params string[] references)
	{
		Add(path, $$"""{ "name": "{{name}}", "references": [{{string.Join(", ", references.Select(reference => $"\"{reference}\""))}}], "allowUnsafeCode": true }""");
	}

	public void AddManifest(params string[] packages)
	{
		Add("Packages/manifest.json", $$"""{ "dependencies": { {{string.Join(", ", packages.Select(package => $"\"{package}\": \"1.0.0\""))}} } }""");
	}

	/// <summary>
	/// Adds a real library, whose content does not matter.
	/// </summary>
	public void AddLibrary(string path)
	{
		Add(path);
		File.Copy(typeof(UnityEngine.Object).Assembly.Location, Path.Combine(Files.ProjectPath, path), true);
	}

	public void AddGameAssemblies(params ReadOnlySpan<string> names)
	{
		foreach (string name in names)
		{
			File.WriteAllText(Path.Combine(GameAssemblies, $"{name}.dll"), "");
		}
	}

	public void Dispose()
	{
		Directory.Delete(root, true);
	}
}
