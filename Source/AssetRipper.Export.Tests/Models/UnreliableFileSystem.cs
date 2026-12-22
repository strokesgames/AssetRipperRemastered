using AssetRipper.IO.Files;

namespace AssetRipper.Export.Tests.Models;

/// <summary>
/// A file system that can create files, and nothing else. The first file cannot be written to its end.
/// </summary>
internal sealed class UnreliableFileSystem : FileSystem
{
	private const int FirstFileSize = 100;

	private readonly List<MemoryStream> files = [];

	public UnreliableFileSystem()
	{
		File = new Files(this);
		Directory = new Directories(this);
		Path = new Paths(this);
	}

	/// <summary>
	/// The content of every file in the order of their creation, also when several had the same path.
	/// </summary>
	public IReadOnlyList<byte[]> CreatedFiles => files.Select(file => file.ToArray()).ToArray();

	public override FileImplementation File { get; }

	public override DirectoryImplementation Directory { get; }

	public override PathImplementation Path { get; }

	public override string TemporaryDirectory { get; set; } = "/temp";

	private sealed class Files(UnreliableFileSystem fileSystem) : FileImplementation(fileSystem)
	{
		public override Stream Create(string path)
		{
			// A stream around an array cannot grow.
			MemoryStream result = fileSystem.files.Count == 0 ? new MemoryStream(new byte[FirstFileSize]) : new MemoryStream();
			fileSystem.files.Add(result);
			return result;
		}
	}

	private sealed class Directories(UnreliableFileSystem fileSystem) : DirectoryImplementation(fileSystem);

	private sealed class Paths(UnreliableFileSystem fileSystem) : PathImplementation(fileSystem);
}
