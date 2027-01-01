using AssetRipper.Export.UnityProjects.ScriptRecovery.Packages;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Editors;

/// <summary>
/// Finds the Unity editor whose compiler fits to a project.
/// </summary>
public static class UnityEditorFinder
{
	/// <summary>
	/// Chooses the editor with the version of the project, or else the newest one that only has another patch.
	/// </summary>
	/// <param name="projectVersion">The version of the project.</param>
	/// <param name="givenPath">The folder of an editor that somebody chose, or null. It is taken whatever its version is.</param>
	public static UnityEditorChoice Find(UnityVersion projectVersion, string? givenPath)
	{
		return Find(projectVersion, givenPath, PackageLocations.GetEditors());
	}

	/// <param name="projectVersion">The version of the project.</param>
	/// <param name="givenPath">The folder of an editor that somebody chose, or null.</param>
	/// <param name="editors">The installed editors.</param>
	internal static UnityEditorChoice Find(UnityVersion projectVersion, string? givenPath, IEnumerable<(string Version, string Folder)> editors)
	{
		List<UnityEditorInstallation> installed = [];
		bool hasUnusableEditor = false;
		foreach ((string version, string folder) in editors)
		{
			if (EditorLayout.Open(folder, version) is { } layout)
			{
				installed.Add(layout.Installation);
			}
			else
			{
				hasUnusableEditor |= TryParse(version, out UnityVersion parsed) && IsSameRelease(parsed, projectVersion);
			}
		}

		if (!string.IsNullOrWhiteSpace(givenPath))
		{
			return FindGiven(projectVersion, givenPath.Trim(), installed);
		}
		if (Choose(projectVersion, installed) is { } editor)
		{
			return new(editor, false, null, installed);
		}
		string release = $"{projectVersion.Major}.{projectVersion.Minor}";
		string problem = hasUnusableEditor
			? $"The installed editor of Unity {release} has no C# compiler that can be started without Unity."
			: $"Unity {projectVersion} is not installed, and no other Unity {release} either. Install one of them with Unity Hub, or give the folder of another editor.";
		return new(null, false, problem, installed);
	}

	private static UnityEditorChoice FindGiven(UnityVersion projectVersion, string path, List<UnityEditorInstallation> installed)
	{
		if (!LocalPath.IsLocal(path))
		{
			return new(null, false, "The Unity editor has to be given with its whole path, and it has to be on this computer. A network path is not used, because the repair starts programs of the editor.", installed);
		}
		if (EditorLayout.Open(path)?.Installation is not { } editor)
		{
			return new(null, false, "The folder that was given for the Unity editor has no editor with a C# compiler.", installed);
		}
		bool isOtherVersion = !TryParse(editor.Version, out UnityVersion version) || !IsSameRelease(version, projectVersion);
		return new(editor, isOtherVersion, null, installed);
	}

	private static UnityEditorInstallation? Choose(UnityVersion projectVersion, List<UnityEditorInstallation> installed)
	{
		UnityEditorInstallation? newest = null;
		UnityVersion newestVersion = default;
		foreach (UnityEditorInstallation editor in installed)
		{
			if (!TryParse(editor.Version, out UnityVersion version) || !IsSameRelease(version, projectVersion))
			{
				continue;
			}
			if (version == projectVersion)
			{
				return editor;
			}
			if (newest is null || version > newestVersion)
			{
				newest = editor;
				newestVersion = version;
			}
		}
		return newest;
	}

	private static bool IsSameRelease(UnityVersion left, UnityVersion right)
	{
		return left.Major == right.Major && left.Minor == right.Minor;
	}

	private static bool TryParse(string text, out UnityVersion version)
	{
		return UnityVersion.TryParse(text, out version, out _);
	}
}
