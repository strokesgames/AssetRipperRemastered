using AssetRipper.IO.Files;

namespace AssetRipper.Export.Tests.ExportFailures;

/// <summary>
/// <see cref="IncompleteFile"/> deletes a file unless it was completed.
/// </summary>
internal class IncompleteFileTests
{
	[Test]
	public async Task FileIsDeletedUnlessItIsCompleted()
	{
		VirtualFileSystem fileSystem = new();
		fileSystem.File.WriteAllText("/complete", "content");
		fileSystem.File.WriteAllText("/incomplete", "content");

		using (IncompleteFile complete = new("/complete", fileSystem))
		using (IncompleteFile incomplete = new("/incomplete", fileSystem))
		{
			complete.Complete();
		}

		using (Assert.Multiple())
		{
			await Assert.That(fileSystem.File.Exists("/complete")).IsTrue();
			await Assert.That(fileSystem.File.Exists("/incomplete")).IsFalse();
		}
	}

	[Test]
	public async Task FileThatWasNeverCreatedIsNoProblem()
	{
		IncompleteFile file = new("/folder/missing", new VirtualFileSystem());

		await Assert.That(file.Dispose).ThrowsNothing();
	}

	[Test]
	public async Task FileThatCannotBeDeletedDoesNotHideTheExportFailure()
	{
		string directory = Path.Combine(Path.GetTempPath(), "AssetRipperTests", $"{nameof(FileThatCannotBeDeletedDoesNotHideTheExportFailure)}_{Guid.NewGuid():N}");
		Directory.CreateDirectory(directory);
		try
		{
			string path = Path.Combine(directory, "file");
			// Windows does not delete an open file. Other systems do, which is fine as well.
			using FileStream open = File.Create(path);
			IncompleteFile file = new(path, LocalFileSystem.Instance);

			await Assert.That(file.Dispose).ThrowsNothing();
		}
		finally
		{
			Directory.Delete(directory, true);
		}
	}
}
