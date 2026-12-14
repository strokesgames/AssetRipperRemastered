using AssetRipper.GUI.Web.ExportJobs;
using TUnit.Core.Enums;

namespace AssetRipper.GUI.Web.Tests.ExportJobs;

internal class ExportStagingTests
{
	[Test]
	public async Task CreateMakesAnEmptyStagingFolderNextToTheDestination()
	{
		using TempFolder temp = new(nameof(CreateMakesAnEmptyStagingFolderNextToTheDestination));
		string destination = Path.Combine(temp.FullName, "Export");

		ExportStaging staging = ExportStaging.Create(destination);

		using (Assert.Multiple())
		{
			await Assert.That(staging.Destination).IsEqualTo(destination);
			await Assert.That(Path.GetDirectoryName(staging.StagingPath)).IsEqualTo(temp.FullName);
			await Assert.That(Path.GetFileName(staging.StagingPath)).StartsWith("Export.partial-");
			await Assert.That(Directory.EnumerateFileSystemEntries(staging.StagingPath).Any()).IsFalse();
			await Assert.That(Directory.Exists(destination)).IsFalse().Because("the destination is only created when the export is moved into place");
			await Assert.That(staging.DestinationHadContent).IsFalse();
		}
	}

	[Test]
	public async Task TrailingSeparatorStillStagesNextToTheDestination()
	{
		using TempFolder temp = new(nameof(TrailingSeparatorStillStagesNextToTheDestination));
		string destination = Path.Combine(temp.FullName, "Export") + Path.DirectorySeparatorChar;

		ExportStaging staging = ExportStaging.Create(destination);

		using (Assert.Multiple())
		{
			await Assert.That(staging.Destination).IsEqualTo(Path.Combine(temp.FullName, "Export"));
			await Assert.That(Path.GetDirectoryName(staging.StagingPath)).IsEqualTo(temp.FullName);
		}
	}

	[Test]
	public async Task CommitMovesTheStagingFolderIntoPlace()
	{
		using TempFolder temp = new(nameof(CommitMovesTheStagingFolderIntoPlace));
		string destination = Path.Combine(temp.FullName, "Export");
		ExportStaging staging = ExportStaging.Create(destination);
		File.WriteAllText(Path.Combine(staging.StagingPath, "new.txt"), "new");

		staging.Commit();

		using (Assert.Multiple())
		{
			await Assert.That(File.ReadAllText(Path.Combine(destination, "new.txt"))).IsEqualTo("new");
			await Assert.That(temp.ListEntries()).IsEqualTo("Export");
		}
	}

	[Test]
	public async Task CommitReplacesTheDestinationOnlyWhenItIsCalled()
	{
		using TempFolder temp = new(nameof(CommitReplacesTheDestinationOnlyWhenItIsCalled));
		string destination = Path.Combine(temp.FullName, "Export");
		Directory.CreateDirectory(Path.Combine(destination, "Sub"));
		File.WriteAllText(Path.Combine(destination, "Sub", "old.txt"), "old");
		string before = TempFolder.Describe(destination);

		ExportStaging staging = ExportStaging.Create(destination);
		File.WriteAllText(Path.Combine(staging.StagingPath, "new.txt"), "new");
		string beforeCommit = TempFolder.Describe(destination);
		staging.Commit();

		using (Assert.Multiple())
		{
			await Assert.That(staging.DestinationHadContent).IsTrue();
			await Assert.That(beforeCommit).IsEqualTo(before).Because("exporting into the staging folder does not touch the destination");
			await Assert.That(File.Exists(Path.Combine(destination, "Sub", "old.txt"))).IsFalse();
			await Assert.That(File.ReadAllText(Path.Combine(destination, "new.txt"))).IsEqualTo("new");
			await Assert.That(temp.ListEntries()).IsEqualTo("Export").Because("neither the staging folder nor the backup of the old destination is left behind");
		}
	}

	[Test]
	[RunOn(OS.Windows)]
	public async Task CommitThatCannotMoveTheExportRestoresThePreviousDestination()
	{
		using TempFolder temp = new(nameof(CommitThatCannotMoveTheExportRestoresThePreviousDestination));
		string destination = Path.Combine(temp.FullName, "Export");
		Directory.CreateDirectory(destination);
		File.WriteAllText(Path.Combine(destination, "old.txt"), "old");
		string before = TempFolder.Describe(destination);
		ExportStaging staging = ExportStaging.Create(destination);
		string exported = Path.Combine(staging.StagingPath, "new.txt");
		File.WriteAllText(exported, "new");

		// On Windows an open file blocks renaming the folder that holds it, so the previous destination is moved
		// aside first and the staging folder then cannot take its place.
		using (FileStream locked = new(exported, FileMode.Open, FileAccess.Read, FileShare.Read))
		{
			await Assert.ThrowsAsync<IOException>(() => Task.Run(staging.Commit));
		}

		using (Assert.Multiple())
		{
			await Assert.That(TempFolder.Describe(destination)).IsEqualTo(before).Because("the previous destination is moved back");
			await Assert.That(File.ReadAllText(exported)).IsEqualTo("new").Because("the finished export is kept in the staging folder");
			await Assert.That(temp.ListEntries()).IsEqualTo($"Export|{Path.GetFileName(staging.StagingPath)}").Because("no backup folder is left behind");
		}
	}

	[Test]
	public async Task DiscardLeavesTheDestinationByteIdentical()
	{
		using TempFolder temp = new(nameof(DiscardLeavesTheDestinationByteIdentical));
		string destination = Path.Combine(temp.FullName, "Export");
		Directory.CreateDirectory(destination);
		File.WriteAllBytes(Path.Combine(destination, "data.bin"), [1, 2, 3, 4]);
		string before = TempFolder.Describe(destination);

		ExportStaging staging = ExportStaging.Create(destination);
		File.WriteAllText(Path.Combine(staging.StagingPath, "data.bin"), "partial");
		staging.Discard();

		using (Assert.Multiple())
		{
			await Assert.That(TempFolder.Describe(destination)).IsEqualTo(before);
			await Assert.That(temp.ListEntries()).IsEqualTo("Export");
		}
	}

	[Test]
	public async Task DiscardRemovesTheParentFoldersItCreated()
	{
		using TempFolder temp = new(nameof(DiscardRemovesTheParentFoldersItCreated));
		string destination = Path.Combine(temp.FullName, "A", "B", "Export");

		ExportStaging staging = ExportStaging.Create(destination);
		bool parentCreated = Directory.Exists(Path.Combine(temp.FullName, "A", "B"));
		staging.Discard();

		using (Assert.Multiple())
		{
			await Assert.That(parentCreated).IsTrue();
			await Assert.That(temp.ListEntries()).IsEqualTo("");
		}
	}

	[Test]
	public async Task DiscardKeepsCreatedParentFoldersThatGainedContent()
	{
		using TempFolder temp = new(nameof(DiscardKeepsCreatedParentFoldersThatGainedContent));
		string destination = Path.Combine(temp.FullName, "A", "B", "Export");

		ExportStaging staging = ExportStaging.Create(destination);
		File.WriteAllText(Path.Combine(temp.FullName, "A", "other.txt"), "other");
		staging.Discard();

		using (Assert.Multiple())
		{
			await Assert.That(Directory.Exists(Path.Combine(temp.FullName, "A", "B"))).IsFalse();
			await Assert.That(File.ReadAllText(Path.Combine(temp.FullName, "A", "other.txt"))).IsEqualTo("other");
		}
	}

	[Test]
	public async Task CommitRefusesContentThatAppearedDuringTheExport()
	{
		using TempFolder temp = new(nameof(CommitRefusesContentThatAppearedDuringTheExport));
		string destination = Path.Combine(temp.FullName, "Export");
		ExportStaging staging = ExportStaging.Create(destination);
		File.WriteAllText(Path.Combine(staging.StagingPath, "export.txt"), "export");
		Directory.CreateDirectory(destination);
		File.WriteAllText(Path.Combine(destination, "external.txt"), "external");

		await Assert.ThrowsAsync<IOException>(() => Task.Run(staging.Commit));
		using (Assert.Multiple())
		{
			await Assert.That(File.ReadAllText(Path.Combine(destination, "external.txt"))).IsEqualTo("external");
			await Assert.That(File.ReadAllText(Path.Combine(staging.StagingPath, "export.txt"))).IsEqualTo("export");
		}
	}

	[Test]
	public async Task DestinationThatIsAFileIsRejected()
	{
		using TempFolder temp = new(nameof(DestinationThatIsAFileIsRejected));
		string destination = Path.Combine(temp.FullName, "Export");
		File.WriteAllText(destination, "file");

		await Assert.ThrowsAsync<IOException>(() => Task.Run(() => ExportStaging.Create(destination)));
		await Assert.That(temp.ListEntries()).IsEqualTo("Export");
	}

	[Test]
	public async Task RootDestinationIsRejected()
	{
		string root = Path.GetPathRoot(Path.GetTempPath())!;
		await Assert.ThrowsAsync<IOException>(() => Task.Run(() => ExportStaging.Create(root)));
	}
}
