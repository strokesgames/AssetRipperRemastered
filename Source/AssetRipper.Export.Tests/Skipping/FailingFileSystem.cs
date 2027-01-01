using AssetRipper.IO.Files;

namespace AssetRipper.Export.Tests.Skipping;

/// <summary>
/// A file system in which a test decides what fails. Everything else is done by another file system.
/// </summary>
/// <param name="files">The other file system.</param>
/// <param name="openRead">Replaces the stream of a file that is read, or throws.</param>
/// <param name="create">Is called with the path of every file before it is created, and can throw.</param>
/// <param name="search">Is called with the path of every folder before its content is listed, and can throw.</param>
internal sealed class FailingFileSystem(FileSystem files, Func<string, Stream, Stream>? openRead = null, Action<string>? create = null, Action<string>? search = null) : FileSystem
{
	private readonly Lock gate = new();

	public override FileImplementation File => field ??= new Files(this);

	public override DirectoryImplementation Directory => field ??= new Directories(this);

	public override PathImplementation Path => files.Path;

	public override string TemporaryDirectory
	{
		get => files.TemporaryDirectory;
		set => files.TemporaryDirectory = value;
	}

	private FileSystem Inner => files;

	private sealed class Files(FailingFileSystem fileSystem) : FileImplementation(fileSystem)
	{
		public override Stream Create(string path)
		{
			lock (fileSystem.gate)
			{
				fileSystem.Creating(path);
				return fileSystem.Inner.File.Create(path);
			}
		}

		public override Stream OpenRead(string path) => fileSystem.Opening(path, fileSystem.Inner.File.OpenRead(path));

		public override bool Exists(string path) => fileSystem.Inner.File.Exists(path);

		public override void Delete(string path) => fileSystem.Inner.File.Delete(path);

		public override byte[] ReadAllBytes(string path) => fileSystem.Inner.File.ReadAllBytes(path);
	}

	private sealed class Directories(FailingFileSystem fileSystem) : DirectoryImplementation(fileSystem)
	{
		public override void Create(string path)
		{
			lock (fileSystem.gate)
			{
				fileSystem.Inner.Directory.Create(path);
			}
		}

		public override bool Exists(string path) => fileSystem.Inner.Directory.Exists(path);

		public override IEnumerable<string> EnumerateDirectories(string path) => GetDirectories(path);

		public override IEnumerable<string> EnumerateFiles(string path) => GetFiles(path);

		public override IEnumerable<string> EnumerateFiles(string path, string searchPattern, SearchOption searchOption)
		{
			fileSystem.Searching(path);
			return fileSystem.Inner.Directory.EnumerateFiles(path, searchPattern, searchOption);
		}

		public override string[] GetDirectories(string path)
		{
			fileSystem.Searching(path);
			return fileSystem.Inner.Directory.GetDirectories(path);
		}

		public override string[] GetFiles(string path)
		{
			fileSystem.Searching(path);
			return fileSystem.Inner.Directory.GetFiles(path);
		}
	}

	private Stream Opening(string path, Stream stream) => openRead?.Invoke(path, stream) ?? stream;

	private void Creating(string path) => create?.Invoke(path);

	private void Searching(string path) => search?.Invoke(path);
}
