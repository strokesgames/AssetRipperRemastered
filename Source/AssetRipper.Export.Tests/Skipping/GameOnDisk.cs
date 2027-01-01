namespace AssetRipper.Export.Tests.Skipping;

/// <summary>
/// A temporary folder for the files of a game, which is deleted afterwards.
/// </summary>
/// <remarks>
/// A test needs real files when a file is read more than once. A <see cref="IO.Files.VirtualFileSystem"/> has one position for all the
/// streams of a file, so the second time it would continue at the end of the first.
/// </remarks>
internal sealed class GameOnDisk : IDisposable
{
	/// <param name="name">The name of the test.</param>
	public GameOnDisk(string name)
	{
		Root = Path.Combine(Path.GetTempPath(), "AssetRipperTests", $"{name}_{Guid.NewGuid():N}");
		Directory.CreateDirectory(Root);
	}

	public string Root { get; }

	/// <summary>
	/// Writes a file, and creates its folder.
	/// </summary>
	/// <param name="path">The path relative to <see cref="Root"/>, with forward slashes.</param>
	/// <param name="contents">The content of the file.</param>
	public void AddFile(string path, byte[] contents)
	{
		string fullPath = Path.Combine(Root, path);
		Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
		File.WriteAllBytes(fullPath, contents);
	}

	public void Dispose()
	{
		try
		{
			Directory.Delete(Root, true);
		}
		catch (IOException)
		{
			// A load that threw still has the files open. Its exception is the one that the test has to show.
		}
	}
}
