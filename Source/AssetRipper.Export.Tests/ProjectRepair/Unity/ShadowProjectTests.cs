using AssetRipper.Export.UnityProjects.ProjectRepair.Compilation;
using AssetRipper.Export.UnityProjects.ProjectRepair.Unity;

namespace AssetRipper.Export.Tests.ProjectRepair.Unity;

internal class ShadowProjectTests
{
	private const string Version = "2022.3.62f3";

	[Test]
	public async Task OnlyScriptsLibrariesAndSettingsAreCopied()
	{
		using RepairFolder folder = new();

		new ShadowProject(folder.Files, folder.ShadowPath).Write(RepairFolder.Project, Version, CancellationToken.None);

		using (Assert.Multiple())
		{
			await Assert.That(RepairFolder.GetFiles(folder.ShadowPath)).IsEquivalentTo(
			[
				"Assets/Scripts/Assembly-CSharp/Game/Door.cs", "Assets/Scripts/Assembly-CSharp/Game/Door.cs.meta",
				"Assets/Scripts/Shop/Shop.cs", "Assets/Scripts/Shop/Shop.cs.meta", "Assets/Scripts/Shop/Shop.asmdef", "Assets/Scripts/Shop/Shop.asmdef.meta",
				"Assets/Plugins/Prices.dll", "Assets/Plugins/Prices.dll.meta",
				"Packages/manifest.json", "ProjectSettings/ProjectSettings.asset", "ProjectSettings/ProjectVersion.txt",
			]);
			await Assert.That(Read(folder, "Assets/Scripts/Shop/Shop.cs.meta")).IsEqualTo("guid of Assets/Scripts/Shop/Shop.cs");
			await Assert.That(Read(folder, "ProjectSettings/ProjectVersion.txt")).IsEqualTo($"m_EditorVersion: {Version}\n");
		}
	}

	[Test]
	public async Task RepairedVersionsAreUsed()
	{
		using RepairFolder folder = new();
		folder.Files.WriteText("Assets/Scripts/Shop/Shop.cs", "repaired");
		folder.Files.WriteText("Packages/manifest.json", "more modules");

		new ShadowProject(folder.Files, folder.ShadowPath).Write(RepairFolder.Project, Version, CancellationToken.None);

		using (Assert.Multiple())
		{
			await Assert.That(Read(folder, "Assets/Scripts/Shop/Shop.cs")).IsEqualTo("repaired");
			await Assert.That(Read(folder, "Packages/manifest.json")).IsEqualTo("more modules");
			await Assert.That(folder.Files.ReadText("ProjectSettings/ProjectVersion.txt")).Contains("2022.3.44f1").Because("the project itself must not change.");
		}
	}

	[Test]
	public async Task OptionsOnlyNameLibraries()
	{
		using RepairFolder folder = new();
		ScriptProject project = RepairFolder.Project with
		{
			Assemblies =
			[
				RepairFolder.Project.Assemblies[0] with { FrameworkLibraries = ["Mono.Security.dll"] },
				RepairFolder.Project.Assemblies[1] with { FrameworkLibraries = ["System.Drawing.dll", "../Evil.dll", "a.dll\n-analyzer:Evil.dll", "a.dll\" -analyzer:Evil.dll"] },
			],
		};

		new ShadowProject(folder.Files, folder.ShadowPath).Write(project, Version, CancellationToken.None);

		using (Assert.Multiple())
		{
			await Assert.That(Read(folder, "Assets/csc.rsp")).IsEqualTo("-r:Mono.Security.dll\n");
			await Assert.That(Read(folder, "Assets/Scripts/Shop/csc.rsp")).IsEqualTo("-r:System.Drawing.dll\n");
		}
	}

	[Test]
	public async Task ASecondVersionOnlyChangesWhatIsDifferent()
	{
		using RepairFolder folder = new();
		ShadowProject shadow = new(folder.Files, folder.ShadowPath);
		shadow.Write(RepairFolder.Project, Version, CancellationToken.None);
		string same = Path.Combine(folder.ShadowPath, "Assets/Scripts/Assembly-CSharp/Game/Door.cs");
		DateTime date = new(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
		File.SetLastWriteTimeUtc(same, date);
		await File.WriteAllTextAsync(Path.Combine(folder.ShadowPath, "Assets/Scripts.meta"), "made by Unity");
		Directory.CreateDirectory(Path.GetDirectoryName(shadow.GetResultPath("Shop"))!);
		await File.WriteAllTextAsync(shadow.GetResultPath("Shop"), "");
		await File.WriteAllTextAsync(Path.Combine(folder.ShadowPath, "Library/ArtifactDB"), "");

		folder.Files.WriteText("Assets/Scripts/Shop/Shop.cs", "repaired");
		shadow.Write(RepairFolder.Project with { Libraries = [] }, Version, CancellationToken.None);

		List<string> files = RepairFolder.GetFiles(folder.ShadowPath);
		using (Assert.Multiple())
		{
			await Assert.That(File.GetLastWriteTimeUtc(same)).IsEqualTo(date);
			await Assert.That(Read(folder, "Assets/Scripts/Shop/Shop.cs")).IsEqualTo("repaired");
			await Assert.That(files).Contains("Assets/Scripts.meta");
			await Assert.That(files).Contains("Library/ArtifactDB");
			await Assert.That(files).DoesNotContain("Assets/Plugins/Prices.dll");
			await Assert.That(files).DoesNotContain("Assets/Plugins/Prices.dll.meta");
			await Assert.That(files).DoesNotContain("Library/ScriptAssemblies/Shop.dll").Because("an old one must not count as a result.");
		}
	}

	[Test]
	public async Task LongPathsNeedAnotherFolder()
	{
		string longName = $"Assets/Scripts/{new string('a', 120)}/{new string('b', 100)}.cs";
		ScriptProject project = RepairFolder.Project with { Assemblies = [RepairFolder.Project.Assemblies[0] with { Sources = [longName] }] };
		string root = Path.GetPathRoot(Path.GetTempPath())!;

		using (Assert.Multiple())
		{
			await Assert.That(ShadowProject.Fits(Path.Combine(root, "work"), RepairFolder.Project)).IsTrue();
			await Assert.That(ShadowProject.Fits(Path.Combine(root, "work"), project)).IsEqualTo(!OperatingSystem.IsWindows());
			await Assert.That(ShadowProject.Fits(Path.Combine(root, new string('c', 90)), RepairFolder.Project)).IsEqualTo(!OperatingSystem.IsWindows());
		}
	}

	private static string Read(RepairFolder folder, string path)
	{
		return File.ReadAllText(Path.Combine(folder.ShadowPath, path));
	}
}
