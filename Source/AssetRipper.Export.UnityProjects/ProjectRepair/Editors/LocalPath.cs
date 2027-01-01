namespace AssetRipper.Export.UnityProjects.ProjectRepair.Editors;

/// <summary>
/// Tells paths on this computer from those on another one.
/// </summary>
internal static class LocalPath
{
	/// <summary>
	/// Whether a path is complete and does not lead to another computer. The path itself is not touched, because on Windows that alone
	/// sends the name of the account to the other computer.
	/// </summary>
	public static bool IsLocal(string path)
	{
		if (!Path.IsPathFullyQualified(path))
		{
			return false;
		}
		string fullPath = Path.GetFullPath(path);
		string? drive = fullPath;
		if (OperatingSystem.IsWindows())
		{
			// Everything else that is complete there begins with \\ or \??\, which can lead anywhere.
			if (!char.IsAsciiLetter(fullPath[0]) || fullPath[1] != ':')
			{
				return false;
			}
			drive = Path.GetPathRoot(fullPath);
		}
		try
		{
			return drive is not null && new DriveInfo(drive).DriveType is not DriveType.Network;
		}
		catch (Exception exception) when (exception is IOException or ArgumentException or UnauthorizedAccessException)
		{
			return false;
		}
	}
}
