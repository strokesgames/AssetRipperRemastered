using AssetRipper.IO.Files.ResourceFiles;

namespace AssetRipper.IO.Files;

/// <summary>
/// Reads the files inside of another file, so that a damaged one does not take the others with it.
/// </summary>
internal static class ContainedRead
{
	/// <summary>
	/// Reads the content of a file.
	/// </summary>
	/// <returns>The file, or a <see cref="FailedFile"/> if it is damaged.</returns>
	public static FileBase TryReadContents(ResourceFile file)
	{
		return TryRead(file.Name, file.FilePath, () => SchemeReader.ReadFile(file));
	}

	/// <summary>
	/// Reads a file.
	/// </summary>
	/// <param name="name">The name of the file.</param>
	/// <param name="filePath">The path of the file that contains it.</param>
	/// <param name="read">Reads the file.</param>
	/// <returns>The file, or a <see cref="FailedFile"/> if it is damaged.</returns>
	public static FileBase TryRead(string name, string filePath, Func<FileBase> read)
	{
		try
		{
			return read();
		}
		catch (Exception ex) when (ex is not (OutOfMemoryException or OperationCanceledException))
		{
			FailedFile failedFile = new();
			failedFile.Name = name;
			failedFile.FilePath = filePath;
			failedFile.StackTrace = ex.ToString();
			return failedFile;
		}
	}
}
