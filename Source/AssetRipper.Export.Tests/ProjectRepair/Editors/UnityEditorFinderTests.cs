using AssetRipper.Export.UnityProjects.ProjectRepair.Editors;
using AssetRipper.Primitives;

namespace AssetRipper.Export.Tests.ProjectRepair.Editors;

/// <summary>
/// Tests which editor <see cref="UnityEditorFinder"/> takes for a project.
/// </summary>
internal class UnityEditorFinderTests
{
	private static readonly string[] Versions = ["2021.3.58f1", "2022.3.62f3", "6000.3.30f1"];

	[Test]
	[Arguments("2022.3.62f3", "2022.3.62f3")]
	[Arguments("2022.3.10f1", "2022.3.70f1")]
	[Arguments("2022.3.99f1", "2022.3.70f1")]
	[Arguments("6000.3.0b4", "6000.3.30f1")]
	[Arguments("2022.2.62f3", null)]
	[Arguments("2023.3.62f3", null)]
	public async Task ExactVersionOrElseTheNewestPatchIsTaken(string project, string? expected)
	{
		using Editors editors = new([.. Versions, "2022.3.70f1", "2022.3.8f1"]);

		UnityEditorChoice choice = UnityEditorFinder.Find(UnityVersion.Parse(project), null, editors.List);

		using (Assert.Multiple())
		{
			await Assert.That(choice.Editor?.Version).IsEqualTo(expected);
			await Assert.That(choice.IsOtherVersion).IsFalse();
			await Assert.That(choice.Problem is null).IsEqualTo(expected is not null);
			await Assert.That(choice.Installed.Select(editor => editor.Version)).IsEquivalentTo((string[])[.. Versions, "2022.3.70f1", "2022.3.8f1"]);
		}
	}

	[Test]
	public async Task MissingEditorIsNamed()
	{
		using Editors editors = new(Versions);

		UnityEditorChoice choice = UnityEditorFinder.Find(UnityVersion.Parse("2019.4.26f1"), " ", editors.List);

		await Assert.That(choice.Problem).IsEqualTo("Unity 2019.4.26f1 is not installed, and no other Unity 2019.4 either. Install one of them with Unity Hub, or give the folder of another editor.");
	}

	[Test]
	public async Task EditorWithoutACompilerIsNoneButIsNotCalledMissing()
	{
		using Editors editors = new(Versions);
		File.Delete(Path.Combine(editors.List[1].Folder, "Editor", "Data", "DotNetSdkRoslyn", "csc.dll"));

		UnityEditorChoice choice = UnityEditorFinder.Find(UnityVersion.Parse("2022.3.1f1"), null, editors.List);

		using (Assert.Multiple())
		{
			await Assert.That(choice.Editor).IsNull();
			await Assert.That(choice.Installed.Count).IsEqualTo(2);
			await Assert.That(choice.Problem).StartsWith("The installed editor of Unity 2022.3 has no C# compiler");
		}
	}

	[Test]
	[Arguments("2019.4.26f1", true)]
	[Arguments("2021.3.1f1", false)]
	public async Task GivenEditorIsTakenWhateverItsVersionIs(string project, bool isOtherVersion)
	{
		using Editors editors = new(Versions);

		UnityEditorChoice choice = UnityEditorFinder.Find(UnityVersion.Parse(project), $" {editors.List[0].Folder} ", []);

		using (Assert.Multiple())
		{
			await Assert.That(choice.Editor?.Version).IsEqualTo("2021.3.58f1");
			await Assert.That(choice.IsOtherVersion).IsEqualTo(isOtherVersion);
			await Assert.That(choice.Problem).IsNull();
		}
	}

	[Test]
	public async Task GivenFolderWithoutAnEditorIsRefusedAlthoughOneIsInstalled()
	{
		using Editors editors = new(Versions);

		UnityEditorChoice choice = UnityEditorFinder.Find(UnityVersion.Parse("2021.3.58f1"), editors.List[0].Folder + "2", editors.List);

		using (Assert.Multiple())
		{
			await Assert.That(choice.Editor).IsNull();
			await Assert.That(choice.Problem).IsEqualTo("The folder that was given for the Unity editor has no editor with a C# compiler.");
			await Assert.That(choice.Problem).DoesNotContain("AssetRipperTests").Because("the text goes into a report that people show to others");
		}
	}

	[Test]
	[Arguments("2021.3.58f1")]
	[Arguments("../2021.3.58f1")]
	public async Task PathThatIsNotCompleteIsRefused(string path)
	{
		UnityEditorChoice choice = UnityEditorFinder.Find(UnityVersion.Parse("2021.3.58f1"), path, []);

		using (Assert.Multiple())
		{
			await Assert.That(choice.Editor).IsNull();
			await Assert.That(choice.Problem).Contains("A network path is not used");
		}
	}

	[Test]
	[Arguments(@"\\127.0.0.1\C$\Unity")]
	[Arguments("//127.0.0.1/C$/Unity")]
	[Arguments(@"\\?\UNC\127.0.0.1\C$\Unity")]
	[Arguments(@"\\.\UNC\127.0.0.1\C$\Unity")]
	[Arguments(@"\??\UNC\127.0.0.1\C$\Unity")]
	[Arguments(@"\\?\C:/Unity")]
	[Arguments(@"C:Unity")]
	[Arguments(@"\Unity")]
	public async Task NetworkPathIsRefusedOnWindows(string path)
	{
		Skip.Unless(OperatingSystem.IsWindows(), "Other systems have no such paths.");

		using (Assert.Multiple())
		{
			await Assert.That(LocalPath.IsLocal(path)).IsFalse();
			await Assert.That(LocalPath.IsLocal(Path.GetTempPath())).IsTrue();
			await Assert.That(UnityEditorFinder.Find(UnityVersion.Parse("2021.3.58f1"), path, []).Editor).IsNull();
		}
	}

	private sealed class Editors(string[] versions) : IDisposable
	{
		private readonly FakeEditor[] editors = [.. versions.Select(Create)];

		public (string Version, string Folder)[] List => [.. editors.Select((editor, index) => (versions[index], editor.Folder))];

		public void Dispose()
		{
			foreach (FakeEditor editor in editors)
			{
				editor.Dispose();
			}
		}

		private static FakeEditor Create(string version)
		{
			if (Versions.Contains(version))
			{
				return FakeEditor.Create(version);
			}
			FakeEditor editor = new(version);
			editor.Add("Editor/Unity.exe", "Editor/Data/Tools/Roslyn/csc.exe", "Editor/Data/Managed/UnityEngine/UnityEngine.dll");
			return editor;
		}
	}
}
