using AssetRipper.Export.UnityProjects.ProjectRepair;
using AssetRipper.Export.UnityProjects.ProjectRepair.Compilation;

namespace AssetRipper.Export.Tests.ProjectRepair.Unity;

/// <summary>
/// An exported project on the disk, with a texture, a scene and some files that must never get to Unity.
/// </summary>
internal sealed class RepairFolder : IDisposable
{
	private readonly string folder = Path.Combine(Path.GetTempPath(), "AssetRipperTests", $"RepairFolder_{Guid.NewGuid():N}");

	public RepairFolder()
	{
		Files = new ProjectFiles(Path.Combine(folder, "ExportedProject"), Path.Combine(folder, "AuxiliaryFiles", "ProjectRepair", "Work"));
		foreach (string path in (string[])
		[
			"Assets/Scripts/Assembly-CSharp/Game/Door.cs", "Assets/Scripts/Shop/Shop.cs", "Assets/Scripts/Shop/Shop.asmdef", "Assets/Plugins/Prices.dll",
			"Assets/Texture2D/Wall.png", "Assets/Scenes/Level.unity",
		])
		{
			Write(path, path);
			Write($"{path}.meta", $"guid of {path}");
		}
		Write("Assets/csc.rsp", "-analyzer:Evil.dll");
		Write("Assets/Scripts/Shop/csc.rsp", "-analyzer:Evil.dll");
		Write("Assets/Scripts/Shop/Other.asmref", "{}");
		Write("Packages/manifest.json", "{ \"dependencies\": { } }");
		Write("ProjectSettings/ProjectSettings.asset", "allowUnsafeCode: 1");
		Write("ProjectSettings/ProjectVersion.txt", "m_EditorVersion: 2022.3.44f1\n");
	}

	public ProjectFiles Files { get; }

	/// <summary>
	/// Where the copy for Unity goes.
	/// </summary>
	public string ShadowPath => Path.Combine(folder, "AuxiliaryFiles", "ProjectRepair", "Unity");

	/// <summary>
	/// A folder for a pretended editor.
	/// </summary>
	public string EditorPath => Path.Combine(folder, "Editor");

	public static ScriptProject Project { get; } = new(
		"2022.3.44f1",
		[
			new ScriptAssembly("Assembly-CSharp", null, ["Assets/Scripts/Assembly-CSharp/Game/Door.cs"], ["Shop"], [], true),
			new ScriptAssembly("Shop", "Assets/Scripts/Shop/Shop.asmdef", ["Assets/Scripts/Shop/Shop.cs"], [], [], false),
		],
		["Assets/Plugins/Prices.dll"],
		new HashSet<string>(),
		true,
		[]);

	public void Write(string relativePath, string text)
	{
		string path = Path.Combine(Files.ProjectPath, relativePath);
		Directory.CreateDirectory(Path.GetDirectoryName(path)!);
		File.WriteAllText(path, text);
	}

	/// <summary>
	/// The files below a folder, relative to it.
	/// </summary>
	public static List<string> GetFiles(string path)
	{
		return [.. Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories).Select(file => Path.GetRelativePath(path, file).Replace('\\', '/'))];
	}

	public void Dispose()
	{
		if (Directory.Exists(folder))
		{
			Directory.Delete(folder, true);
		}
	}
}
