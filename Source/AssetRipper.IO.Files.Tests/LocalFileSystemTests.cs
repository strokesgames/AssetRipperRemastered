namespace AssetRipper.IO.Files.Tests;

/// <summary>
/// The temporary directory of <see cref="LocalFileSystem"/>.
/// </summary>
internal class LocalFileSystemTests
{
	[Test]
	public async Task FirstTemporaryFilesCanBeCreatedInParallel()
	{
		const int ThreadCount = 8;
		// The directory is chosen and tested once per file system, so every round needs a new one.
		for (int round = 0; round < 25; round++)
		{
			LocalFileSystem fileSystem = new();
			using Barrier barrier = new(ThreadCount);
			Task<string>[] tasks = Enumerable.Range(0, ThreadCount)
				.Select(_ => Task.Factory.StartNew(() =>
				{
					barrier.SignalAndWait();
					return fileSystem.File.CreateTemporary();
				}, TaskCreationOptions.LongRunning))
				.ToArray();

			string[] files = await Task.WhenAll(tasks);
			bool allExist = files.All(File.Exists);
			fileSystem.DeleteTemporaryDirectory();

			await Assert.That(allExist).IsTrue().Because("no thread may delete the directory after another one has used it");
		}
	}
}
