using AssetRipper.Export.UnityProjects.ProjectRepair;
using AssetRipper.Export.UnityProjects.ProjectRepair.Saving;
using System.Text;

namespace AssetRipper.Export.Tests.ProjectRepair.Saving;

/// <summary>
/// Tests <see cref="ProjectWriter"/>: all repaired files get into the project, or none.
/// </summary>
internal class ProjectWriterTests
{
	private readonly string folder = Path.Combine(Path.GetTempPath(), "AssetRipperTests", $"{nameof(ProjectWriterTests)}_{Guid.NewGuid():N}");

	private string ProjectPath => Path.Combine(folder, "ExportedProject");
	private string RepairFolder => Path.Combine(folder, "AuxiliaryFiles", "ProjectRepair");

	[Before(Test)]
	public void CreateProject()
	{
		Directory.CreateDirectory(Path.Combine(ProjectPath, "Assets"));
		Write("Assets/A.cs", "class A {}");
		Write("Assets/B.cs", "class B {}");
	}

	[After(Test)]
	public void DeleteProject()
	{
		Directory.Delete(folder, true);
	}

	[Test]
	public async Task TheOldVersionsAndTheHashesAreKept()
	{
		ProjectFiles files = CreateFiles();
		files.WriteText("Assets/A.cs", "class A2 {}");
		files.WriteText("Assets/csc.rsp", "-r:Mono.Security.dll");

		IReadOnlyList<string> saved = new ProjectWriter(files, RepairFolder).Save();

		RepairJournal journal = RepairJournal.Read(RepairFolder);
		using (Assert.Multiple())
		{
			await Assert.That(saved).IsEquivalentTo(["Assets/A.cs", "Assets/csc.rsp"]);
			await Assert.That(Read("Assets/A.cs")).IsEqualTo("class A2 {}");
			await Assert.That(Read("Assets/csc.rsp")).IsEqualTo("-r:Mono.Security.dll");
			await Assert.That(await File.ReadAllTextAsync(Path.Combine(RepairFolder, "Before", "Assets", "A.cs"))).IsEqualTo("class A {}");
			await Assert.That(journal.Files).IsEquivalentTo(
			[
				new RepairedFile("Assets/A.cs", Hash("class A {}"), Hash("class A2 {}")),
				new RepairedFile("Assets/csc.rsp", null, Hash("-r:Mono.Security.dll")),
			]);
			await Assert.That(ListFiles()).IsEquivalentTo(["A.cs", "B.cs", "csc.rsp"]).Because("nothing may be left over");
		}
	}

	[Test]
	[Arguments(1)]
	[Arguments(2)]
	[Arguments(3)]
	[Arguments(4)]
	[Arguments(5)]
	public async Task AFileThatCannotBeReplacedPutsEverythingBack(int failing)
	{
		// The order is: two old versions, the journal, two scripts and a new file.
		ProjectFiles files = CreateFiles();
		files.WriteText("Assets/A.cs", "class A2 {}");
		files.WriteText("Assets/B.cs", "class B2 {}");
		files.WriteText("Assets/csc.rsp", "-r:Mono.Security.dll");
		int moves = 0;
		ProjectWriter writer = new(files, RepairFolder, (source, destination) =>
		{
			if (++moves == failing + 1)
			{
				throw new IOException("Another program has the file.");
			}
			File.Move(source, destination, true);
		});

		ProjectRepairException? exception = await Assert.That(() => writer.Save()).Throws<ProjectRepairException>();

		using (Assert.Multiple())
		{
			await Assert.That(exception!.Message).StartsWith("The repaired scripts could not be saved at ").And.EndsWith(", so the project is as before: Another program has the file.");
			await Assert.That(Read("Assets/A.cs")).IsEqualTo("class A {}");
			await Assert.That(Read("Assets/B.cs")).IsEqualTo("class B {}");
			await Assert.That(ListFiles()).IsEquivalentTo(["A.cs", "B.cs"]);
			await Assert.That(RepairJournal.Read(RepairFolder).Files).IsEmpty();
		}
	}

	[Test]
	public async Task AFileThatCannotBePreparedChangesNothing()
	{
		ProjectFiles files = CreateFiles();
		files.WriteText("Assets/A.cs", "class A2 {}");
		// The new version is written to this path, so a folder there is in the way.
		Directory.CreateDirectory(Path.Combine(ProjectPath, "Assets", "2.repair"));

		await Assert.That(() => new ProjectWriter(files, RepairFolder).Save()).Throws<ProjectRepairException>();

		await Assert.That(Read("Assets/A.cs")).IsEqualTo("class A {}");
		await Assert.That(RepairJournal.Read(RepairFolder).Files).IsEmpty();
	}

	/// <summary>
	/// A large game takes many minutes, and the project can be open in an editor at the same time.
	/// </summary>
	[Test]
	[Arguments("class Mine {}")]
	[Arguments(null)]
	public async Task AScriptThatSomebodyEditsDuringTheRepairIsNotOverwritten(string? edited)
	{
		ProjectFiles files = CreateFiles();
		files.ReadText("Assets/A.cs");
		if (edited is null)
		{
			File.Delete(Path.Combine(ProjectPath, "Assets", "A.cs"));
		}
		else
		{
			Write("Assets/A.cs", edited);
		}
		files.WriteText("Assets/A.cs", "class A2 {}");
		files.WriteText("Assets/B.cs", "class B2 {}");

		ProjectRepairException? exception = await Assert.That(() => new ProjectWriter(files, RepairFolder).Save()).Throws<ProjectRepairException>();

		using (Assert.Multiple())
		{
			await Assert.That(exception!.Message).Contains("1 script was changed or deleted by somebody else").And.Contains("Assets/A.cs");
			await Assert.That(File.Exists(Path.Combine(ProjectPath, "Assets", "A.cs")) ? Read("Assets/A.cs") : null).IsEqualTo(edited);
			await Assert.That(Read("Assets/B.cs")).IsEqualTo("class B {}").Because("the repaired scripts belong together");
			await Assert.That(RepairJournal.Read(RepairFolder).Files).IsEmpty();
		}
	}

	/// <summary>
	/// Programs for version control mark files as read-only. The first repair cannot do anything, but the next one can, and it says which file it was.
	/// </summary>
	[Test]
	public async Task AReadOnlyScriptIsNamedAndLeavesNothingBehind()
	{
		if (!OperatingSystem.IsWindows())
		{
			Skip.Test("Only Windows refuses to replace a read-only file.");
		}
		FileInfo script = new(Path.Combine(ProjectPath, "Assets", "A.cs"));
		script.IsReadOnly = true;
		ProjectFiles files = CreateFiles();
		files.WriteText("Assets/A.cs", "class A2 {}");
		ProjectRepairException? exception = await Assert.That(() => new ProjectWriter(files, RepairFolder).Save()).Throws<ProjectRepairException>();
		script.IsReadOnly = false;

		string[] left = [.. Directory.EnumerateFiles(files.WorkPath, "*", SearchOption.AllDirectories).Where(file => File.GetAttributes(file).HasFlag(FileAttributes.ReadOnly))];
		new ProjectWriter(files, RepairFolder).Save();

		using (Assert.Multiple())
		{
			await Assert.That(exception!.Message).Contains("Assets/A.cs, which is read-only");
			await Assert.That(left).IsEmpty();
			await Assert.That(Read("Assets/A.cs")).IsEqualTo("class A2 {}");
		}
	}

	/// <summary>
	/// The export cuts the names of scripts to what the system allows, so there is no room for a longer name beside them.
	/// </summary>
	[Test]
	public async Task AScriptCanHaveTheLongestNameThatTheSystemAllows()
	{
		string path = $"Assets/{new string('N', 252)}.cs";
		Write(path, "class N {}");
		ProjectFiles files = CreateFiles();
		files.WriteText(path, "class N2 {}");

		new ProjectWriter(files, RepairFolder).Save();

		await Assert.That(Read(path)).IsEqualTo("class N2 {}");
	}

	[Test]
	public async Task TheNextRepairStartsFromTheExportedFiles()
	{
		ProjectFiles first = CreateFiles();
		first.WriteText("Assets/A.cs", "class A2 {}");
		first.WriteText("Assets/csc.rsp", "-r:Mono.Security.dll");
		new ProjectWriter(first, RepairFolder).Save();

		ProjectFiles second = CreateFiles();
		ProjectWriter writer = new(second, RepairFolder);
		writer.StartFromExport();
		string started = second.ReadText("Assets/A.cs") + second.ReadText("Assets/csc.rsp");
		writer.Save();

		using (Assert.Multiple())
		{
			await Assert.That(started).IsEqualTo("class A {}");
			await Assert.That(Read("Assets/A.cs")).IsEqualTo("class A {}");
			await Assert.That(ListFiles()).IsEquivalentTo(["A.cs", "B.cs"]).Because("the file that the first repair added is gone again");
			await Assert.That(RepairJournal.Read(RepairFolder).Files).IsEmpty();
		}
	}

	[Test]
	public async Task AFileThatSomebodyChangedAfterTheRepairStays()
	{
		ProjectFiles first = CreateFiles();
		first.WriteText("Assets/A.cs", "class A2 {}");
		new ProjectWriter(first, RepairFolder).Save();
		Write("Assets/A.cs", "class Mine {}");

		ProjectFiles second = CreateFiles();
		ProjectWriter writer = new(second, RepairFolder);
		writer.StartFromExport();
		writer.Save();

		await Assert.That(second.Changed).IsEmpty();
		await Assert.That(Read("Assets/A.cs")).IsEqualTo("class Mine {}");
	}

	[Test]
	public async Task AnExportedFileComesBackWithAllItsBytes()
	{
		byte[] exported = [.. Encoding.UTF8.Preamble, .. "{}"u8];
		await File.WriteAllBytesAsync(Path.Combine(ProjectPath, "Assets", "A.asmdef"), exported);
		ProjectFiles first = CreateFiles();
		first.WriteText("Assets/A.asmdef", "{ }");
		new ProjectWriter(first, RepairFolder).Save();

		ProjectFiles second = CreateFiles();
		ProjectWriter writer = new(second, RepairFolder);
		writer.StartFromExport();
		writer.Save();

		await Assert.That(await File.ReadAllBytesAsync(Path.Combine(ProjectPath, "Assets", "A.asmdef"))).IsEquivalentTo(exported);
	}

	[Test]
	[Arguments("../Outside.cs")]
	[Arguments("/Outside.cs")]
	public async Task AJournalCannotNameFilesOutsideOfTheProject(string path)
	{
		await File.WriteAllTextAsync(Path.Combine(folder, "Outside.cs"), "class Outside {}");
		Directory.CreateDirectory(RepairFolder);
		RepairJournal journal = new([new RepairedFile(path, null, Hash("class Outside {}"))]);
		await File.WriteAllBytesAsync(Path.Combine(RepairFolder, RepairJournal.FileName), journal.ToBytes());

		await Assert.That(RepairJournal.Read(RepairFolder).FindRepaired(CreateFiles(), RepairFolder)).IsEmpty();
	}

	[Test]
	[Arguments("")]
	[Arguments("{}")]
	[Arguments("[1]")]
	public async Task ABrokenJournalIsAnEmptyOne(string text)
	{
		Directory.CreateDirectory(RepairFolder);
		await File.WriteAllTextAsync(Path.Combine(RepairFolder, RepairJournal.FileName), text);

		await Assert.That(RepairJournal.Read(RepairFolder).Files).IsEmpty();
	}

	[Test]
	public async Task TheJournalHasTheseNames()
	{
		string json = Encoding.UTF8.GetString(new RepairJournal([new RepairedFile("Assets/A.cs", "1", "2")]).ToBytes());

		await Assert.That(json.ReplaceLineEndings("").Replace(" ", "")).IsEqualTo("""{"files":[{"path":"Assets/A.cs","before":"1","after":"2"}]}""");
	}

	private ProjectFiles CreateFiles() => new(ProjectPath, Path.Combine(RepairFolder, $"Work_{Guid.NewGuid():N}"));

	private string Read(string path) => File.ReadAllText(Path.Combine(ProjectPath, path));

	private void Write(string path, string text) => File.WriteAllText(Path.Combine(ProjectPath, path), text);

	private IEnumerable<string> ListFiles() => Directory.EnumerateFileSystemEntries(ProjectPath, "*", SearchOption.AllDirectories).Where(File.Exists).Select(path => Path.GetFileName(path));

	private static string Hash(string text) => RepairJournal.GetHash(Encoding.UTF8.GetBytes(text));
}
