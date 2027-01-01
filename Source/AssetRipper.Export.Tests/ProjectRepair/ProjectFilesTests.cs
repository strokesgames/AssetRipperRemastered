using AssetRipper.Export.UnityProjects.ProjectRepair;

namespace AssetRipper.Export.Tests.ProjectRepair;

/// <summary>
/// Tests that <see cref="ProjectFiles"/> keeps repaired versions apart from the project.
/// </summary>
internal class ProjectFilesTests
{
	private const string Door = "Assets/Scripts/Game/Door.cs";
	private const string Text = "class Door { }";
	private const string Repaired = "class Door { int \u00fc; }";

	private readonly string root = Path.Combine(Path.GetTempPath(), "AssetRipperTests", $"ProjectFiles_{Guid.NewGuid():N}");
	private readonly ProjectFiles files;

	private string ProjectPath => Path.Combine(root, "ExportedProject");

	public ProjectFilesTests()
	{
		files = new ProjectFiles(ProjectPath, Path.Combine(root, "AuxiliaryFiles", "ProjectRepair", "Work"));
	}

	[Before(HookType.Test)]
	public void SetUp()
	{
		Directory.CreateDirectory(Path.Combine(ProjectPath, "Assets", "Scripts", "Game"));
		File.WriteAllText(Path.Combine(ProjectPath, Door), Text);
	}

	[After(HookType.Test)]
	public void TearDown()
	{
		Directory.Delete(root, true);
	}

	[Test]
	public async Task WritingNeverChangesTheProject()
	{
		files.WriteText(Door, Repaired);
		files.WriteText("Assets/csc.rsp", "-r:Mono.Security.dll");

		using (Assert.Multiple())
		{
			await Assert.That(Directory.EnumerateFiles(ProjectPath, "*", SearchOption.AllDirectories).Count()).IsEqualTo(1);
			await Assert.That(await File.ReadAllTextAsync(Path.Combine(ProjectPath, Door))).IsEqualTo(Text);
			await Assert.That(files.ReadText(Door)).IsEqualTo(Repaired);
			await Assert.That(files.Exists("Assets/csc.rsp")).IsTrue().Because("a new file counts as well");
			await Assert.That(files.Exists("Assets/mcs.rsp")).IsFalse();
			await Assert.That(files.Changed).IsEquivalentTo([Door, "Assets/csc.rsp"]);
			foreach (string changed in files.Changed)
			{
				await Assert.That(files.GetPhysicalPath(changed)).StartsWith(files.WorkPath);
			}
		}
	}

	[Test]
	public async Task NewVersionsAreUtf8WithoutAByteOrderMark()
	{
		files.WriteText(Door, "\u00fc");

		await Assert.That(await File.ReadAllBytesAsync(files.GetPhysicalPath(Door))).IsEquivalentTo(new byte[] { 0xC3, 0xBC });
	}

	[Test]
	public async Task PathsOfBothVersionsLeadBackToTheFile()
	{
		string original = files.GetPhysicalPath(Door);
		files.WriteText(Door, Repaired);
		string repaired = files.GetPhysicalPath(Door);

		using (Assert.Multiple())
		{
			await Assert.That(repaired).IsNotEqualTo(original);
			await Assert.That(Path.GetExtension(repaired)).IsEqualTo(".cs");
			await Assert.That(files.GetRelativePath(original)).IsEqualTo(Door);
			await Assert.That(files.GetRelativePath(repaired)).IsEqualTo(Door);
			await Assert.That(files.GetRelativePath(Path.Combine(root, "Other.cs"))).IsNull();
			await Assert.That(files.GetRelativePath(ProjectPath)).IsNull();
			await Assert.That(files.GetRelativePath("Door.cs")).IsNull().Because("nobody knows which folder it is relative to");
		}
	}

	[Test]
	public async Task RestoreForgetsTheNewVersion()
	{
		files.WriteText(Door, Repaired);
		string repaired = files.GetPhysicalPath(Door);

		files.Restore(Door);
		files.Restore(Door);

		using (Assert.Multiple())
		{
			await Assert.That(files.ReadText(Door)).IsEqualTo(Text);
			await Assert.That(files.Changed).IsEmpty();
			await Assert.That(File.Exists(repaired)).IsFalse();
			await Assert.That(files.GetRelativePath(repaired)).IsEqualTo(Door).Because("a message of the compiler can still name it");
		}

		files.WriteText(Door, Repaired);
		await Assert.That(files.ReadText(Door)).IsEqualTo(Repaired);
	}

	[Test]
	[Arguments("../Door.cs")]
	[Arguments("Assets/../../Door.cs")]
	[Arguments("Assets//Door.cs")]
	[Arguments("/Door.cs")]
	[Arguments("")]
	public async Task PathsThatLeaveTheProjectAreRefused(string path)
	{
		using (Assert.Multiple())
		{
			await Assert.That(() => files.WriteText(path, Text)).Throws<ArgumentException>();
			await Assert.That(() => files.GetPhysicalPath(path)).Throws<ArgumentException>();
			await Assert.That(() => files.ReadText(path)).Throws<ArgumentException>();
			await Assert.That(files.Changed).IsEmpty();
		}
	}
}
